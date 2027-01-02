import { randomBytes } from 'node:crypto';

/**
 * The panel's webview page as the host hands it to VS Code (plan §15g M7, m10): a STATIC shell. It carries no daemon
 * data at all — the data arrives afterwards by `postMessage` and the page builds its DOM with `createElement` /
 * `textContent` (`media/panel.js`) — so there is nothing here to escape, and the TypeScript doctrine's
 * `scriptInterpolation` scan stays green with an EMPTY allowlist.
 *
 * <p>The only values interpolated are this render's nonce (128 bits from `crypto.randomBytes`, checked to be hex), the
 * `media/` URIs VS Code produced (checked to hold no quote or angle bracket) and the title, elements and script names of a
 * closed table of this module's own constants (`PAGES`). The CSP allows nothing by
 * default and scripts / styles only by that nonce: no inline handler, no `eval`, no remote load.</p>
 */

export interface ShellParts {
  readonly nonce: string;
  /** The webview's URI of a file under `media/`. */
  readonly media: (file: string) => string;
  readonly page: Page;
  /** The source that VS Code gives for the extension's own files (`webview.cspSource`), for the one page with pictures. */
  readonly images?: string;
}

export type Page = 'side' | 'logs' | 'archive' | 'settings' | 'machines' | 'logDatabase' | 'help';

/** Each page's title, the elements that its scripts fill, and the scripts, in this order. */
const PAGES: { readonly [P in Page]: { readonly title: string; readonly body: readonly string[]; readonly scripts: readonly string[] } } = {
  side: { title: 'AI OS Care', body: ['<div id="alerts"></div>', '<nav id="machines"></nav>', '<main id="side"></main>'], scripts: ['machines.js', 'side.js'] },
  logs: { title: 'AI OS Care — Logs', body: ['<nav id="machines"></nav>', '<main id="panel"></main>', '<main id="logs"></main>'], scripts: ['machines.js', 'panel.js', 'logs.js'] },
  archive: { title: 'AI OS Care — Archive', body: ['<main id="archive"></main>'], scripts: ['archive.js'] },
  settings: { title: 'AI OS Care — Settings', body: ['<main id="settings"></main>'], scripts: ['settings.js'] },
  machines: { title: 'AI OS Care — Machines', body: ['<main id="machines-page"></main>'], scripts: ['machinesPage.js'] },
  logDatabase: { title: 'AI OS Care — Log database', body: ['<main id="log-database"></main>'], scripts: ['logPage.js'] },
  help: { title: 'AI OS Care — Help', body: ['<main id="help"></main>'], scripts: ['help.js'] },
};

const NONCE = /^[0-9a-f]{32}$/;
const SAFE_SOURCE = /^[\w\s/:.*'-]+$/;
const SAFE_URI = /^[^"'<>\s]+$/;

/** A fresh nonce for one render. */
export function newNonce(): string {
  return randomBytes(16).toString('hex');
}

function checkedUri(uri: string): string {
  if (!SAFE_URI.test(uri)) {
    throw new Error('panelShell: a media URI holds a quote, an angle bracket or a space');
  }

  return uri;
}

/** Only the help page has pictures, and only from the extension's own folder. */
function imageRule(images: string | undefined): string {
  if (images !== undefined && !SAFE_SOURCE.test(images)) {
    throw new Error('panelShell: the source of the pictures is no source');
  }

  return images === undefined ? '' : ` img-src ${images};`;
}

export function panelShell({ nonce, media, page, images }: ShellParts): string {
  if (!NONCE.test(nonce)) {
    throw new Error('panelShell: the nonce must be 32 hex characters');
  }
  const { title, body, scripts } = PAGES[page];

  return [
    '<!DOCTYPE html>',
    '<html lang="en">',
    '<head>',
    '<meta charset="utf-8">',
    `<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-${nonce}'; style-src 'nonce-${nonce}';${imageRule(images)}">`,
    '<meta name="viewport" content="width=device-width, initial-scale=1">',
    `<link rel="stylesheet" nonce="${nonce}" href="${checkedUri(media('panel.css'))}">`,
    `<title>${title}</title>`,
    '</head>',
    '<body>',
    ...body,
    ...scripts.map((file) => `<script nonce="${nonce}" src="${checkedUri(media(file))}"></script>`),
    '</body>',
    '</html>',
  ].join('\n');
}

/** The webview options: scripts on (the page script), command URIs OFF, resources only from `media/`. */
export function panelOptions<T>(media: T): { enableScripts: boolean; enableCommandUris: boolean; localResourceRoots: T[] } {
  return { enableScripts: true, enableCommandUris: false, localResourceRoots: [media] };
}
