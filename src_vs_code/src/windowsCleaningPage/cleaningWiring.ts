import * as vscode from 'vscode';

import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { SchedulerHost } from '../scheduler/schedulerHost';
import type { Numbers } from '../settings/numbers';
import type { TasksHost } from '../windowsTasks/tasksHost';
import { CleaningPanel } from './cleaningPanel';

/** The page "Cleaning on Windows" on the extension's own parts: itself, its command and its serializer. */

interface CleaningPageParts {
  readonly tasks: TasksHost;
  readonly scheduler: SchedulerHost;
  readonly windowsClient: WindowsCareClient;
  readonly log: { readonly error: (line: string) => void };
  readonly numbers: () => Numbers;
  readonly openSettings: () => void;
  readonly openRuns: () => void;
}

export function windowsCleaningPage(context: vscode.ExtensionContext, { tasks, scheduler, windowsClient, log, numbers, openSettings, openRuns }: CleaningPageParts): CleaningPanel {
  const page = new CleaningPanel(context.extensionUri, {
    tasks, scheduler, reads: tasks.cleanup, client: windowsClient, openSettings, openRuns,
    nowUtcMs: () => Date.now(), sleep: (ms) => new Promise((resolve) => { setTimeout(resolve, ms); }),
    pollMs: () => numbers().followPollSeconds * 1000, ceilingMs: () => numbers().followCeilingMinutes * 60_000,
  }, (line) => { log.error(line); });
  context.subscriptions.push(
    page,
    vscode.commands.registerCommand('wslCare.openWindowsCleaning', () => { page.show(); }),
    vscode.window.registerWebviewPanelSerializer(CleaningPanel.viewType, { deserializeWebviewPanel: (restored) => { page.restore(restored); return Promise.resolve(); } }),
  );

  return page;
}
