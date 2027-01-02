import * as vscode from 'vscode';

import { parseSwitchMessage, type SwitchMessage, type SwitchView } from '../servers/switchView';
import type { SideView } from './sideView';
import { parsePageMessage, type PageMessage } from '../panel/messages';
import { JoinedPosts } from '../panel/joinedPosts';
import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';

/**
 * The side panel, a `WebviewView` in the AI OS Care side bar. Thin wiring: the page is the static shell of `panel/panelHtml.ts`; its
 * data is posted to it on every change, the switch and the figures in one message; what the page sends is validated against the closed sets of `panel/messages.ts` and
 * `servers/switchView.ts`, and handed to the host.
 *
 * Opening the panel, or making it visible again, asks for a refresh.
 */

interface SidePanelHost {
  readonly view: () => SideView;
  readonly machines: () => SwitchView;
  readonly onChange: (listener: () => void) => () => void;
  readonly refresh: () => void;
  readonly page: (message: PageMessage) => void;
  readonly machine: (message: SwitchMessage) => void;
}

export class PanelProvider implements vscode.WebviewViewProvider, vscode.Disposable {
  static readonly viewId = 'wslCare.panel';

  private view: vscode.WebviewView | undefined;
  private rendered: number | undefined;
  private readonly unsubscribe: () => void;
  private readonly posts = new JoinedPosts((message) => { void this.view?.webview.postMessage(message); });

  constructor(private readonly extensionUri: vscode.Uri, private readonly host: SidePanelHost) {
    this.unsubscribe = host.onChange(() => this.post());
  }

  resolveWebviewView(view: vscode.WebviewView): void {
    this.view = view;
    const [media, kit] = [vscode.Uri.joinPath(this.extensionUri, 'media'), vscode.Uri.joinPath(this.extensionUri, 'dist', 'kit')];
    const uriIn = (folder: vscode.Uri) => (file: string): string => view.webview.asWebviewUri(vscode.Uri.joinPath(folder, file)).toString();
    view.webview.options = panelOptions(media, kit);
    view.webview.html = panelShell({ nonce: newNonce(), media: uriIn(media), kit: uriIn(kit), page: 'side' });
    view.webview.onDidReceiveMessage((raw: unknown) => this.receive(raw));
    view.onDidChangeVisibility(() => { if (this.isVisible()) { this.host.refresh(); } });
    view.onDidDispose(() => { this.view = undefined; });
    this.host.refresh();
  }

  /** How many figures the page last reported drawing — read by the extension-host scenarios. */
  lastRendered(): number | undefined {
    return this.rendered;
  }

  isVisible(): boolean {
    return this.view?.visible === true;
  }

  dispose(): void {
    this.unsubscribe();
    this.posts.dispose();
  }

  private receive(raw: unknown): void {
    const [chosen, message] = [parseSwitchMessage(raw), parsePageMessage(raw)];
    if (chosen !== undefined) {
      this.host.machine(chosen);
    }
    if (message !== undefined) {
      this.pageMessage(message);
    }
  }

  private pageMessage(message: PageMessage): void {
    if (message.type === 'rendered') {
      this.rendered = message.rows;
    } else if (message.type === 'ready') {
      this.post();
    } else {
      this.host.page(message);
    }
  }

  private post(): void {
    if (this.view !== undefined) {
      this.posts.put('machines', () => this.host.machines());
      this.posts.put('side', () => this.host.view());
    }
  }
}
