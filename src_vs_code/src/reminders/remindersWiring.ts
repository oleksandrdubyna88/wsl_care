import * as vscode from 'vscode';

import type { WslCareClient } from '../client/WslCareClient';
import type { Poller } from '../poll/poller';
import { THIS_WSL } from '../servers/machines';
import type { MachineChoice } from '../servers/machineChoice';
import type { OutcomeStore } from '../state/outcomeStore';
import { noticeText } from '../text/safeText';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { HealthNoticeHost, MUTE, OPEN_PANEL } from './healthNoticeHost';
import { RemindersHost } from './remindersHost';

/** What the person is told without asking, and its VS Code side. In Test mode no notification is shown, and each counts as dismissed. */

interface NoticeParts {
  readonly testMode: boolean;
  readonly client: WslCareClient;
  readonly store: OutcomeStore;
  readonly poller: Poller;
  readonly log: { readonly error: (line: string) => void };
  readonly focused: () => boolean;
  /** The texts of the health notices that Test mode did not show. */
  readonly healthNotices: string[];
}

/** The reminders (#216): an old daemon and dry run left on. */
export function remindersOf(context: vscode.ExtensionContext, parts: NoticeParts, update: () => void): RemindersHost {
  const host = new RemindersHost({
    read: (request) => parts.client.read(request, DEFAULT_TARGET), status: () => parts.store.snapshot().status, wallNow: () => Date.now(), seen: context.globalState, update,
    offer: async (old) => !parts.testMode
      && (await vscode.window.showInformationMessage(`AI OS Care: daemon ${old.installed} is installed, ${old.available} is available.`, 'Update', 'Later')) === 'Update',
  });
  context.subscriptions.push({ dispose: parts.store.onChange(() => { void host.statusChanged().catch((e: unknown) => { parts.log.error(`reminders: ${String(e)}`); }); }) });

  return host;
}

/** The message when a check becomes critical (#221). *Open panel* shows this WSL, for the message is about this PC. */
export function followHealth(context: vscode.ExtensionContext, parts: NoticeParts, choice: MachineChoice, openPanel: string): void {
  const record = (text: string): Promise<undefined> => { parts.healthNotices.push(text); return Promise.resolve(undefined); };
  const host = new HealthNoticeHost({
    snapshot: () => parts.store.snapshot(), focused: parts.focused, setting: () => vscode.workspace.getConfiguration('wslCare').get<unknown>('notifications'),
    durable: context.globalState, wallNow: () => Date.now(), storeNow: () => performance.now(), log: (line) => { parts.log.error(line); },
    show: (text) => (parts.testMode ? record(text) : vscode.window.showWarningMessage(noticeText(text), OPEN_PANEL, MUTE)),
    openPanel: () => { choice.choose(THIS_WSL); void vscode.commands.executeCommand(openPanel); },
  });
  context.subscriptions.push({ dispose: parts.poller.onPolled(() => { void host.polled(); }) });
}
