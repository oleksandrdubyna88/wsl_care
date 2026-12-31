import * as vscode from 'vscode';

import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import { MachinesController, type MachinesControllerOptions } from './machinesController';

/** The Machines page as VS Code shows it: one `WebviewPanel`, opened by the button of the side panel. Thin wiring over `MachinesController`. */
export class MachinesPanel implements vscode.Disposable {
  static readonly viewType = 'wslCare.machines';

  readonly controller: MachinesController;
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();

  constructor(private readonly extensionUri: vscode.Uri, options: Omit<MachinesControllerOptions, 'post'>, private readonly log: (line: string) => void) {
    this.controller = new MachinesController({ ...options, post: (view) => { void this.slot.current()?.webview.postMessage({ type: 'machines', view }); } });
  }

  /** Opens the page, or shows the open one and checks again. */
  show(): void {
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel(MachinesPanel.viewType, 'AI OS Care — Machines', vscode.ViewColumn.Active, panelOptions(this.media())));
    if (created) {
      this.wire(panel);
    } else {
      this.follow(this.controller.checkAll());
    }
  }

  changed(): void {
    if (this.slot.current() !== undefined) {
      this.controller.changed();
    }
  }

  dispose(): void {
    this.slot.dispose();
  }

  private media(): vscode.Uri {
    return vscode.Uri.joinPath(this.extensionUri, 'media');
  }

  private wire(panel: vscode.WebviewPanel): void {
    const media = this.media();
    panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => panel.webview.asWebviewUri(vscode.Uri.joinPath(media, file)).toString(), page: 'machines' });
    panel.webview.onDidReceiveMessage((raw: unknown) => { this.follow(this.controller.receive(raw)); });
  }

  private follow(work: Promise<void>): void {
    work.catch((error: unknown) => { this.log(`machines page: ${String(error)}`); });
  }
}
