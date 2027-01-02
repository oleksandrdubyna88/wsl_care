import * as vscode from 'vscode';

import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import { CleaningController, type CleaningOptions } from './cleaningController';

/** The page "Cleaning on Windows" as VS Code shows it: one `WebviewPanel`, opened from the Settings page. Thin wiring over `CleaningController`. */
export class CleaningPanel implements vscode.Disposable {
  static readonly viewType = 'wslCare.windowsCleaning';

  readonly controller: CleaningController;
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();

  constructor(private readonly extensionUri: vscode.Uri, options: Omit<CleaningOptions, 'post'>, private readonly log: (line: string) => void) {
    this.controller = new CleaningController({ ...options, post: (view) => { void this.slot.current()?.webview.postMessage({ type: 'windowsCleaning', view }); } });
  }

  /** Opens the page, or shows the open one and reads again. */
  show(): void {
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel(CleaningPanel.viewType, 'AI OS Care — Cleaning on Windows', vscode.ViewColumn.Active, panelOptions(this.media())));
    if (created) {
      this.wire(panel);
    } else {
      this.follow(this.controller.refresh());
    }
  }

  /** The page of before a reload: it reads everything again. */
  restore(panel: vscode.WebviewPanel): void {
    if (this.slot.adopt(panel)) {
      this.wire(panel);
    }
  }

  dispose(): void {
    this.controller.dispose();
    this.slot.dispose();
  }

  private media(): vscode.Uri {
    return vscode.Uri.joinPath(this.extensionUri, 'media');
  }

  private wire(panel: vscode.WebviewPanel): void {
    const media = this.media();
    let seen = true;
    panel.webview.options = panelOptions(media);
    panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => panel.webview.asWebviewUri(vscode.Uri.joinPath(media, file)).toString(), page: 'windowsCleaning' });
    panel.onDidDispose(() => { this.controller.closed(); });
    panel.onDidChangeViewState(() => {
      // Another window may have changed the task meanwhile. The same page that only got the focus is not read again.
      if (panel.visible && !seen) {
        this.follow(this.controller.refresh());
      }
      seen = panel.visible;
    });
    panel.webview.onDidReceiveMessage((raw: unknown) => { this.follow(this.controller.receive(raw)); });
  }

  private follow(work: Promise<void>): void {
    work.catch((error: unknown) => { this.log(`page Cleaning on Windows: ${String(error)}`); });
  }
}
