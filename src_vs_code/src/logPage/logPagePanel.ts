import * as os from 'node:os';

import * as vscode from 'vscode';

import type { InstallUi } from '../install/installUi';
import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import { LogPageController, type LogPageOptions, type LogPageUi } from './logPageController';

/** The page "Log database" as VS Code shows it: one `WebviewPanel`, opened by the button of the side panel. Thin wiring over `LogPageController`. */
export class LogPagePanel implements vscode.Disposable {
  static readonly viewType = 'wslCare.logDatabase';

  readonly controller: LogPageController;
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();

  constructor(private readonly extensionUri: vscode.Uri, options: Omit<LogPageOptions, 'post'>, private readonly log: (line: string) => void) {
    this.controller = new LogPageController({ ...options, post: (view) => { void this.slot.current()?.webview.postMessage({ type: 'logDatabase', view }); } });
  }

  /** Opens the page, or shows the open one and reads again. */
  show(): void {
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel(LogPagePanel.viewType, 'AI OS Care — Log database', vscode.ViewColumn.Active, panelOptions(this.media())));
    if (created) {
      this.wire(panel);
    } else {
      this.follow(this.controller.refresh());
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
    panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => panel.webview.asWebviewUri(vscode.Uri.joinPath(media, file)).toString(), page: 'logDatabase' });
    panel.webview.onDidReceiveMessage((raw: unknown) => { this.follow(this.controller.receive(raw)); });
  }

  private follow(work: Promise<void>): void {
    work.catch((error: unknown) => { this.log(`log database page: ${String(error)}`); });
  }
}

/** A window on a WSL or a server may offer that machine's folders; the database and its daemon are on this one. */
function localPath({ scheme, fsPath }: vscode.Uri): string {
  if (scheme !== 'file') {
    throw new Error('That place is on the other machine of this window. Choose one of this PC, or do it from a window that is not connected to a WSL or a server.');
  }

  return fsPath;
}

async function picked(options: vscode.OpenDialogOptions): Promise<string | undefined> {
  const chosen = await vscode.window.showOpenDialog({ canSelectMany: false, defaultUri: vscode.Uri.file(os.homedir()), ...options });

  return chosen?.map(localPath)[0];
}

/** The questions and the terminal are the installation's; in Test mode those are recorded, and no dialog opens. */
export function logPageUi({ confirm, run }: InstallUi, testMode: boolean): LogPageUi {
  const pick = testMode ? (): Promise<undefined> => Promise.resolve(undefined) : picked;

  return {
    confirm, run,
    pickFolder: (title) => pick({ canSelectFolders: true, canSelectFiles: false, title, openLabel: 'Choose this folder' }),
    pickDatabase: (title) => pick({ canSelectFolders: false, canSelectFiles: true, title, openLabel: 'Choose this file', filters: { 'Log database': ['db'], 'All files': ['*'] } }),
    reveal: (file) => { if (!testMode) { void vscode.commands.executeCommand('revealFileInOS', vscode.Uri.file(file)); } },
  };
}
