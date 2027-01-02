import * as vscode from 'vscode';

import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import { SettingsController, type SettingsControllerOptions } from './settingsController';

/** The Settings page as VS Code shows it: one `WebviewPanel`, opened by the gear of the side panel. Thin wiring over `SettingsController`. */
export class SettingsPanel implements vscode.Disposable {
  static readonly viewType = 'wslCare.settings';

  readonly controller: SettingsController;
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();

  constructor(private readonly extensionUri: vscode.Uri, options: Omit<SettingsControllerOptions, 'post' | 'postBuildFolders' | 'postWslc' | 'showBuildFolders'>, private readonly log: (line: string) => void) {
    const post = (message: unknown): void => { void this.slot.current()?.webview.postMessage(message); };
    this.controller = new SettingsController({
      ...options, post: (view) => { post({ type: 'settings', view }); }, postBuildFolders: (view) => { post({ type: 'buildFolders', view }); }, postWslc: (blocks) => { post({ type: 'wslc', blocks }); }, showBuildFolders: () => { post({ type: 'showBuildFolders' }); },
    });
  }

  /** Opens the page, or shows the open one and reads again. */
  show(): void {
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel(SettingsPanel.viewType, 'AI OS Care — Settings', vscode.ViewColumn.Active, panelOptions(this.media())));
    if (created) {
      this.wire(panel);
    } else {
      this.follow(this.controller.refresh());
    }
  }

  /** Opens the page at the button of the old build folders. */
  showBuildFolders(): void {
    this.controller.wantBuildFolders();
    this.show();
  }

  /** The state below the buttons may have changed. */
  blocksChanged(): void {
    if (this.slot.current() !== undefined) {
      this.controller.buildFoldersChanged();
      this.controller.wslContainersChanged();
    }
  }

  /** The chosen machine, or its distribution, may have changed. */
  machineChanged(): void {
    if (this.slot.current() !== undefined) {
      this.follow(this.controller.machineChanged());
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
    panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => panel.webview.asWebviewUri(vscode.Uri.joinPath(media, file)).toString(), page: 'settings' });
    panel.onDidDispose(() => { this.controller.closed(); });
    panel.webview.onDidReceiveMessage((raw: unknown) => { this.follow(this.controller.receive(raw)); });
  }

  private follow(work: Promise<void>): void {
    work.catch((error: unknown) => { this.log(`settings page: ${String(error)}`); });
  }
}
