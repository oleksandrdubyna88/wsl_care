import { randomBytes } from 'node:crypto';

/**
 * The panel's webview page as the host hands it to VS Code (plan §15g M7, m10): a STATIC shell. It carries no daemon
 * data at all — the data arrives afterwards by `postMessage` and the page builds its DOM with `createElement` /
 * `textContent` (`media/panel.js`) — so there is nothing here to escape, and the TypeScript doctrine's
 * `scriptInterpolation` scan stays green with an EMPTY allowlist.
 *
 * <p>The only values interpolated are this render's nonce (128 bits from `crypto.randomBytes`, checked to be hex), the
 * URIs of `media/` and of the kit that VS Code produced (checked to hold no quote or angle bracket) and the title, elements and script names of a
 * closed table of this module's own constants (`PAGES`). The CSP allows nothing by
 * default and scripts / styles only by that nonce: no inline handler, no `eval`, no remote load.</p>
 */

interface ShellParts {
  readonly nonce: string;
  /** The webview's URI of a file under `media/`. */
  readonly media: (file: string) => string;
  /** The webview's URI of a file under `dist/kit/`, for the pages with parts of the webview kit. */
  readonly kit?: (file: string) => string;
  readonly page: Page;
  /** The source that VS Code gives for the extension's own files (`webview.cspSource`), for the one page with pictures. */
  readonly images?: string;
}

export type Page = 'side' | 'logs' | 'archive' | 'settings' | 'machines' | 'logDatabase' | 'windowsCleaning' | 'help';

interface PageParts {
  readonly title: string;
  readonly body: readonly string[];
  readonly kit?: readonly ('kit.css' | 'kit.js')[];
  readonly scripts: readonly string[];
}

/** The list of machines; the kit's class has the colours of its status marks. */
const MACHINES = '<nav id="machines" class="kit-tabs" aria-label="Machines"></nav>';
/** The chosen machine: its name, and what happens with it now. */
const CHOSEN = '<header id="machine"></header>';

/** Each page's title, the elements that its scripts fill, the parts of the kit, and the scripts, in this order. */
const PAGES: { readonly [P in Page]: PageParts } = {
  side: { title: 'AI OS Care', body: ['<div id="alerts"></div>', MACHINES, CHOSEN, '<main id="side"></main>'], kit: ['kit.css'], scripts: ['machines.js', 'side.js'] },
  logs: {
    title: 'AI OS Care — Logs',
    body: ['<div data-columns>', MACHINES, '<div data-chosen>', CHOSEN, '<div id="tabs"><main id="panel"></main><main id="logs"></main></div>', '</div>', '</div>'],
    kit: ['kit.css', 'kit.js'], scripts: ['machines.js', 'panel.js', 'logs.js'],
  },
  // The same columns as the Logs page, filled by the page's own script: its list has the two sides, not the machines.
  archive: {
    title: 'AI OS Care — Archive', body: ['<div data-columns>', '<nav id="machines" aria-label="Archive of"></nav>', '<div data-chosen>', CHOSEN, '<main id="archive"></main>', '</div>', '</div>'],
    scripts: ['archive.js'],
  },
  settings: { title: 'AI OS Care — Settings', body: ['<main id="settings"></main>'], scripts: ['settings.js'] },
  machines: { title: 'AI OS Care — Machines', body: ['<main id="machines-page"></main>'], scripts: ['machinesPage.js'] },
  logDatabase: { title: 'AI OS Care — Log database', body: ['<main id="log-database"></main>'], scripts: ['logPage.js'] },
  windowsCleaning: { title: 'AI OS Care — Cleaning on Windows', body: ['<main id="windows-cleaning"></main>'], scripts: ['windowsCleaning.js'] },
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

function styleTag(nonce: string, uri: string): string {
  return `<link rel="stylesheet" nonce="${nonce}" href="${checkedUri(uri)}">`;
}

function scriptTag(nonce: string, uri: string): string {
  return `<script nonce="${nonce}" src="${checkedUri(uri)}"></script>`;
}

/** The kit's files of a page with this ending, before the page's own. */
function kitUris(page: Page, kit: ShellParts['kit'], ending: '.css' | '.js'): readonly string[] {
  return (PAGES[page].kit ?? []).filter((file) => file.endsWith(ending)).map((file) => {
    if (kit === undefined) {
      throw new Error(`panelShell: the page ${page} needs the kit`);
    }

    return kit(file);
  });
}

export function panelShell({ nonce, media, kit, page, images }: ShellParts): string {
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
    ...[...kitUris(page, kit, '.css'), media('panel.css')].map((uri) => styleTag(nonce, uri)),
    `<title>${title}</title>`,
    '</head>',
    '<body>',
    ...body,
    ...[...kitUris(page, kit, '.js'), ...scripts.map(media)].map((uri) => scriptTag(nonce, uri)),
    '</body>',
    '</html>',
  ].join('\n');
}

/** The webview options: scripts on (the page script), command URIs OFF, resources only from `media/`, and from the kit's folder for a page that uses it. */
export function panelOptions<T>(...roots: readonly T[]): { enableScripts: boolean; enableCommandUris: boolean; localResourceRoots: T[] } {
  return { enableScripts: true, enableCommandUris: false, localResourceRoots: [...roots] };
}
