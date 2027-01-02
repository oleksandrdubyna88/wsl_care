import * as vscode from 'vscode';

import type { CleanupHost } from '../cleanup/cleanupHost';
import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { WslCareClient } from '../client/WslCareClient';
import type { OutcomeStore } from '../state/outcomeStore';
import type { TasksHost } from '../windowsTasks/tasksHost';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import type { ArchiveRestore } from './archiveController';
import { ArchivePanel } from './archivePanel';
import { archiveWindowsOf } from './archiveWindows';

/** The Archive page on the extension's own parts: what it reads, its command, and the changes it follows. */

interface ArchivePageParts {
  readonly client: WslCareClient;
  readonly windowsClient: WindowsCareClient;
  readonly tasks: TasksHost;
  readonly store: OutcomeStore;
  readonly host: CleanupHost;
  readonly log: { readonly error: (line: string) => void };
}

export function archivePanel(context: vscode.ExtensionContext, { client, windowsClient, tasks, store, log, host }: ArchivePageParts): ArchivePanel {
  // E10.S2b: *Restore* is the cleanup host's — the page hands it entry ids as text and reads its facts; it never touches root/.
  const restore: ArchiveRestore = { facts: () => ({ inFlight: host.restoreInFlight(), state: host.controls().state, blocker: host.restoreBlocker() }), start: (ids) => host.restore(ids, DEFAULT_TARGET) };
  const error = (line: string): void => { log.error(line); };

  return new ArchivePanel(context.extensionUri, { read: (request) => client.read(request, DEFAULT_TARGET), status: () => store.snapshot().status, restore, windows: archiveWindowsOf(windowsClient, tasks, error) }, error);
}

/** The page itself, its command (also *Open archive…* of the archive section), the status, the restore and the staged copy it follows, its serializer. */
export function archivePageSubscriptions(page: ArchivePanel, { store, host, tasks }: Pick<ArchivePageParts, 'store' | 'host' | 'tasks'>): vscode.Disposable[] {
  return [
    page,
    vscode.commands.registerCommand('wslCare.openArchive', () => page.show()),
    { dispose: store.onChange(() => { page.statusChanged(); }) },
    { dispose: host.onChange(() => { page.restoreChanged(); }) },
    { dispose: tasks.onChange(() => { page.windowsChanged(); }) },
    vscode.window.registerWebviewPanelSerializer(ArchivePanel.viewType, { deserializeWebviewPanel: (restored) => { page.restore(restored); return Promise.resolve(); } }),
  ];
}
