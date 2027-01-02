import * as vscode from 'vscode';

import { newNonce, panelOptions, panelShell } from '../panel/panelHtml';
import { PanelSlot } from '../panel/panelSlot';
import { articleIdOf, chosenLanguage, type ArticleId, type HelpTexts, type Language } from './catalog';
import { parseHelpMessage, type HelpMessage } from './helpMessages';
import { helpView } from './helpView';
import { articleMarkdown, helpMarkdown } from './markdown';

/** The page "Help": one `WebviewPanel`, opened by the yellow question mark of the side panel. It reads nothing of the machine. */

const SETTING = 'helpLanguage';

interface HelpOptions {
  readonly settings: () => vscode.WorkspaceConfiguration;
  readonly version: string;
  readonly log: (line: string) => void;
}

/** The texts, and the language they are in. */
interface Loaded {
  readonly language: Language;
  readonly texts: HelpTexts;
}

class HelpPanel implements vscode.Disposable {
  private readonly slot = new PanelSlot<vscode.WebviewPanel>();
  /** What the command asked for, until the page says that it is open: afterwards the page keeps its own place. */
  private open: ArticleId | '' = '';

  constructor(private readonly extensionUri: vscode.Uri, private readonly options: HelpOptions) {}

  /** Opens the page, or shows the open one; with an article, that one. */
  show(article: ArticleId | undefined): void {
    this.open = article ?? '';
    const { panel, created } = this.slot.open(() => vscode.window.createWebviewPanel('wslCare.help', 'AI OS Care — Help', vscode.ViewColumn.Active, panelOptions(this.media())));
    if (created) {
      panel.webview.html = panelShell({ nonce: newNonce(), media: (file) => this.url(panel, file), page: 'help', images: panel.webview.cspSource });
      panel.webview.onDidReceiveMessage((raw: unknown) => { this.heard(parseHelpMessage(raw)); });
    } else if (article !== undefined) {
      this.run(this.post());
    }
  }

  /** The language setting changed: the page shows the same place in the other language. */
  languageChanged(): void {
    this.run(this.post());
  }

  dispose(): void {
    this.slot.dispose();
  }

  private media(): vscode.Uri {
    return vscode.Uri.joinPath(this.extensionUri, 'media');
  }

  private url(panel: vscode.WebviewPanel, file: string): string {
    return panel.webview.asWebviewUri(vscode.Uri.joinPath(this.media(), file)).toString();
  }

  private language(): Language {
    return chosenLanguage(this.options.settings().get<unknown>(SETTING), vscode.env.language);
  }

  private async read(language: Language): Promise<Loaded> {
    const bytes = await vscode.workspace.fs.readFile(vscode.Uri.joinPath(this.media(), 'help', `${language}.json`));

    return { language, texts: JSON.parse(new TextDecoder().decode(bytes)) as HelpTexts };
  }

  /** A language whose file can not be read is shown in English. */
  private async texts(language: Language): Promise<Loaded> {
    try {
      return await this.read(language);
    } catch (error) {
      this.options.log(`help page: ${language} can not be read: ${String(error)}`);

      return this.read('en');
    }
  }

  private async post(): Promise<void> {
    const asked = this.language();
    const { language, texts } = await this.texts(asked);
    const panel = this.slot.current();
    // The language changed while the file was read: that change posts its own answer.
    if (panel !== undefined && asked === this.language()) {
      await panel.webview.postMessage({ type: 'help', view: helpView({ texts, language, open: this.open }, (file) => this.url(panel, file)) });
    }
  }

  private run(work: Promise<void>): void {
    work.catch((error: unknown) => {
      this.options.log(`help page: ${String(error)}`);
      void vscode.window.showErrorMessage(`The help did not work: ${String(error)}`);
    });
  }

  private heard(message: HelpMessage | undefined): void {
    if (message !== undefined) {
      this.run(this.receive(message));
    }
  }

  private async receive(message: HelpMessage): Promise<void> {
    if (message.type === 'ready') {
      await this.post();
    } else if (message.type === 'opened') {
      this.open = '';
    } else if (message.type === 'language') {
      await this.saveLanguage(message.language);
    } else {
      await this.copy(message);
    }
  }

  /** When the setting can not be saved, the page shows its real language again. */
  private async saveLanguage(language: Language): Promise<void> {
    try {
      await this.options.settings().update(SETTING, language, vscode.ConfigurationTarget.Global);
    } catch (error) {
      void vscode.window.showWarningMessage(`The language of the help was not saved: ${String(error)}`);
      await this.post();
    }
  }

  /** For a question to an AI assistant: the article, or all of them, with the version they describe. The page hears when it is done. */
  private async copy(message: HelpMessage): Promise<void> {
    const { texts } = await this.texts(this.language());
    await vscode.env.clipboard.writeText(`AI OS Care ${this.options.version}\n\n${message.type === 'copy' ? articleMarkdown(message.id, texts) : helpMarkdown(texts)}`);
    await this.slot.current()?.webview.postMessage({ type: 'copied' });
  }
}

/** The page with its command, which may name an article, and the change of its language. */
export function helpPage(context: vscode.ExtensionContext, options: HelpOptions): void {
  const page = new HelpPanel(context.extensionUri, options);
  context.subscriptions.push(
    page, vscode.commands.registerCommand('wslCare.openHelp', (article?: unknown) => { page.show(articleIdOf(article)); }),
    vscode.workspace.onDidChangeConfiguration((event) => { if (event.affectsConfiguration(`wslCare.${SETTING}`)) { page.languageChanged(); } }),
  );
}
