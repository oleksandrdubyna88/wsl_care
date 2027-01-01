import * as vscode from 'vscode';

import type { SourceId } from '../client/storeVerbs';
import { parsePageMessage, type PageMessage } from '../panel/messages';
import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import type { PanelView } from '../panel/view';
import { parseSwitchMessage, type LogsTab, type SwitchMessage, type SwitchView } from '../servers/switchView';
import { LogsController, type LogsControllerOptions } from './logsController';
import type { Period } from './period';

/**
 * The Logs page (plan §7.4) as VS Code shows it: ONE `WebviewPanel` in the editor area, opened by *Logs* in the panel's
 * title bar (`wslCare.openLogs`) and by *Logs* beside *Last cleanup* (that run). Thin wiring. The page has the machine switch
 * and two halves: *Now*, the full view of the chosen machine (`media/panel.js`), and *History*, the runs (`media/logs.js`, `LogsController`):
 *
 * - the page is the panel's STATIC shell (`panel/panelHtml.ts`, page `logs`): a fresh nonce per render, the same
 *   nonce-only CSP, scripts on, command URIs OFF, resources only from `media/` (§7.2's rules, one implementation) — and
 *   the panel's ONE stylesheet, `media/panel.css`;
 * - what the page sends goes to the controller's closed set; what the controller builds is posted back as `{type: 'history'}`, and the *Now* half as `{type: 'view'}`;
 * - exactly ONE panel receives the views (`panel/panelSlot.ts`, review K3; shared with the Archive page since E10.S2a): it is created or revealed synchronously, before any
 *   await, and a panel VS Code restores while one is open is disposed;
 * - a page open when the window reloads is restored by `registerWebviewPanelSerializer` (the manifest's
 *   `onWebviewPanel:wslCare.logs`): it reopens on the PERSISTED period — the controller's, not the webview's state;
 * - a change of the chosen machine or of its `status` re-posts the page: *This run* follows what the daemon has answered (review C3).
 */

/** The *Now* half and the switch: the host's (`side/pages.ts`). */
export interface LogsNow {
  readonly view: () => PanelView;
  readonly machines: (tab: LogsTab) => SwitchView;
  readonly refresh: () => void;
  readonly page: (message: PageMessage) => void;
  readonly machine: (message: SwitchMessage) => void;
  /** Chooses the machine with these collected runs; false when there is none. */
  readonly source: (id: SourceId) => boolean;
}

export class LogsPanel implements vscode.Disposable {
  static readonly viewType = 'wslCare.logs';

  readonly controller: LogsController;
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();
  private tab: LogsTab = 'now';
  private rendered: number | undefined;

  constructor(private readonly extensionUri: vscode.Uri, options: Omit<LogsControllerOptions, 'post'>, private readonly now: LogsNow, private readonly log: (line: string) => void) {
    this.controller = new LogsController({ ...options, post: (view) => this.send({ type: 'history', view }) });
  }

  /** Opens (or reveals) the page: on the *History* of `period` when given, else as it was. */
  async show(period?: Period): Promise<void> {
    this.tab = period === undefined ? this.tab : 'history';
    const media = vscode.Uri.joinPath(this.extensionUri, 'media');
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel(LogsPanel.viewType, 'AI OS Care — Logs', vscode.ViewColumn.Active, panelOptions(media)));
    if (!created) {
      this.postNow();
      await this.controller.open(period);
      return;
    }
    this.wire(panel);
    if (period !== undefined) {
      // The selection is made before its persist awaits; the new page's `ready` reads it.
      await this.controller.choose(period);
    }
  }

  /** Opens the page on the history of the machine that the log database has under this id, its own or that of all PCs. */
  async showRunsOf(id: SourceId): Promise<void> {
    if (!this.now.source(id)) {
      void vscode.window.showInformationMessage('AI OS Care: the log database has no runs of this machine any more.');
      return;
    }
    this.tab = 'history';
    await this.show();
  }

  /** The serializer's restore after a reload — wired when no panel is open, disposed when one is. */
  restore(panel: vscode.WebviewPanel): void {
    if (this.slot.adopt(panel)) {
      this.wire(panel);
    }
  }

  /** The chosen machine, its `status` or a part of the *Now* half changed: the open page is posted again. */
  changed(): void {
    if (this.isOpen()) {
      this.postNow();
      this.follow(this.controller.changed());
    }
  }

  isOpen(): boolean {
    return this.slot.current() !== undefined;
  }

  /** How many rows the *Now* half last reported drawing — read by the extension-host scenarios. */
  lastRendered(): number | undefined {
    return this.rendered;
  }

  dispose(): void {
    this.slot.dispose();
  }

  private wire(panel: vscode.WebviewPanel): void {
    const media = vscode.Uri.joinPath(this.extensionUri, 'media');
    panel.webview.options = panelOptions(media);
    panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => panel.webview.asWebviewUri(vscode.Uri.joinPath(media, file)).toString(), page: 'logs' });
    panel.webview.onDidReceiveMessage((raw: unknown) => this.receive(raw));
    this.now.refresh();
  }

  /** Both halves are in one document. Their closed sets have no type in common, so each message has one reader. */
  private receive(raw: unknown): void {
    this.follow(this.controller.receive(raw));
    const [chosen, message] = [parseSwitchMessage(raw), parsePageMessage(raw)];
    if (chosen !== undefined) {
      this.switched(chosen);
    }
    if (message !== undefined) {
      this.pageMessage(message);
    }
  }

  private switched(message: SwitchMessage): void {
    if (message.type === 'tab') {
      this.tab = message.tab;
      this.postNow();
    } else {
      // A machine that only the database has is shown with its history alone.
      this.tab = message.type === 'recorded' ? 'history' : this.tab;
      this.now.machine(message);
      this.changed();
    }
  }

  private pageMessage(message: PageMessage): void {
    if (message.type === 'rendered') {
      this.rendered = message.rows;
    } else if (message.type === 'ready') {
      this.postNow();
    } else {
      this.now.page(message);
    }
  }

  private postNow(): void {
    this.send({ type: 'machines', view: this.now.machines(this.tab) });
    this.send({ type: 'view', view: this.now.view() });
  }

  private send(message: { readonly type: string; readonly view: unknown }): void {
    void this.slot.current()?.webview.postMessage(message);
  }

  /** The detached edge (as cleanupHost's): a fault is written to the extension's log, never an unhandled rejection. */
  private follow(work: Promise<void>): void {
    work.catch((error: unknown) => this.log(`logs page: ${String(error)}`));
  }
}
