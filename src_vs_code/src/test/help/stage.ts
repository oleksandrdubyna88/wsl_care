import { panelShell, type Page } from '../../panel/panelHtml';

/** One picture of the help: the html of a page as VS Code would show it, on a stage that looks like VS Code. The data are invented. */

export type ReadMedia = (file: string) => string;

export interface Frame {
  readonly html: (mediaFolder: string, read: ReadMedia) => string;
  /** How long a GIF shows it. */
  readonly ms?: number | undefined;
}

export interface Scene {
  /** The file's name in media/help, without its ending. */
  readonly name: string;
  readonly width: number;
  /** More than one makes a GIF. */
  readonly frames: readonly Frame[];
}

const THEME: Readonly<Record<string, string>> = {
  'font-family': '"Segoe UI", "Noto Sans", "DejaVu Sans", sans-serif', 'font-size': '13px', 'editor-font-family': '"DejaVu Sans Mono", monospace', foreground: '#cccccc',
  descriptionForeground: '#9d9d9d', disabledForeground: '#7f7f7f', errorForeground: '#f85149', focusBorder: '#0078d4', 'editor-background': '#1f1f1f', 'editor-foreground': '#cccccc',
  'sideBar-background': '#181818', 'panel-border': '#3a3a3a', 'widget-border': '#3a3a3a', 'input-background': '#313131', 'input-foreground': '#cccccc', 'input-border': '#3c3c3c',
  'button-background': '#0078d4', 'button-foreground': '#ffffff', 'button-hoverBackground': '#026ec1', 'button-secondaryBackground': '#313131', 'button-secondaryForeground': '#cccccc',
  'button-border': '#3c3c3c', 'textLink-foreground': '#4daafc', 'textCodeBlock-background': '#2b2b2b', 'badge-background': '#616161', 'badge-foreground': '#f8f8f8',
  'editorWarning-foreground': '#cca700', 'editorError-foreground': '#f14c4c', 'testing-iconPassed': '#73c991', 'charts-green': '#89d185', 'charts-blue': '#3794ff', 'charts-orange': '#d18616', 'charts-purple': '#b180d7', 'charts-yellow': '#cca700',
  'charts-red': '#f14c4c', 'inputValidation-warningBackground': '#352a05', 'inputValidation-warningBorder': '#b89500', 'inputValidation-errorBackground': '#5a1d1d',
  'inputValidation-errorBorder': '#be1100', 'inputValidation-infoBackground': '#063b49', 'inputValidation-infoBorder': '#007acc', 'list-hoverBackground': '#2a2d2e',
  'list-activeSelectionBackground': '#04395e', 'list-activeSelectionForeground': '#ffffff', 'statusBar-background': '#181818', 'statusBar-foreground': '#cccccc',
  'statusBarItem-warningBackground': '#7a6400', 'statusBarItem-errorBackground': '#c72e0f', 'dropdown-background': '#313131', 'dropdown-foreground': '#cccccc', 'dropdown-border': '#3c3c3c',
  'checkbox-background': '#313131', 'checkbox-border': '#3c3c3c', 'editorInfo-foreground': '#3794ff',
};

const STAGE_CSS = `
  html { background: #1f1f1f; }
  body { margin: 0; padding: 0 !important; }
  .stage { padding: 10px 14px 14px; background: var(--stage, #1f1f1f); box-sizing: border-box; position: relative; }
  .titlebar { display: flex; align-items: center; gap: 11px; font-size: 11px; color: #cccccc; padding: 2px 0 8px; letter-spacing: .3px; }
  .titlebar b { flex: 1; font-weight: 600; }
  .titlebar svg { width: 16px; height: 16px; display: block; }
  .tab { display: inline-block; font-size: 13px; padding: 7px 14px; margin: -10px 0 10px -14px; border-top: 2px solid #0078d4; background: #1f1f1f; color: #fff; }
  .lit { outline: 2px solid #e3b341; outline-offset: 2px; border-radius: 3px; }
  .veil { position: absolute; inset: 0; z-index: 9; background: rgba(0,0,0,.45); display: flex; align-items: center; justify-content: center; }
  .modal { background: #252526; border: 1px solid #454545; border-radius: 6px; box-shadow: 0 8px 30px #000; width: min(470px, 86%); padding: 18px 20px 16px; font-size: 13px; }
  .modal p { white-space: pre-line; color: #b9b9b9; margin: 8px 0 16px; }
  .modal div { display: flex; justify-content: flex-end; gap: 8px; }
  .fake { padding: 5px 13px; border-radius: 2px; background: #313131; color: #ccc; font-size: 12px; }
  .fake.main { background: #0078d4; color: #fff; }
  pre.terminal { margin: 0; font: 12.5px/1.5 "DejaVu Sans Mono", monospace; white-space: pre-wrap; color: #cccccc; }
  pre.terminal i { font-style: normal; color: #89d185; }
  .bar { display: flex; flex-wrap: wrap; gap: 0; background: #181818; border: 1px solid #2b2b2b; margin: 6px 0; font-size: 12px; }
  .bar span { padding: 4px 10px; }
  .toast { background: #252526; border: 1px solid #454545; border-radius: 4px; padding: 12px 14px; font-size: 13px; box-shadow: 0 4px 16px #000; margin: 6px 0; }
  .toast div { display: flex; justify-content: flex-end; gap: 8px; margin-top: 10px; }
  .cap { color: #9d9d9d; font-size: 12px; margin: 12px 0 2px; }
`;

export function escaped(text: string): string {
  return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

const NONCE = '0'.repeat(32);

export interface Show {
  /** What is above the page: the title of a tab, or the title row of the side panel. */
  readonly head?: string;
  /** What lies over the page, e.g. a question of VS Code. */
  readonly over?: string;
  /** The elements to mark, and to press before the picture. */
  readonly lit?: readonly string[];
  readonly press?: readonly string[];
  /** An input, and what is typed there. */
  readonly type?: readonly [selector: string, text: string];
  readonly side?: boolean;
  /** Elements that the picture leaves out. */
  readonly without?: readonly string[];
}

/** A frame of one of the extension's own pages: `posts` is what the host would send to it. */
export function pageFrame(page: Page, posts: readonly unknown[], show: Show = {}, ms?: number): Frame {
  return {
    ms,
    html: (_folder, read) => {
      const shell = panelShell({ nonce: NONCE, media: (file) => file, kit: (file) => `../dist/kit/${file}`, page });
      const script = [
        'const posted = []; window.acquireVsCodeApi = () => ({ postMessage: (m) => posted.push(m), getState: () => undefined, setState: () => undefined });',
        ...[...shell.matchAll(/<script nonce="[^"]+" src="([^"]+)">/g)].map((found) => read(found[1] ?? '')),
        `for (const data of ${JSON.stringify(posts)}) { window.dispatchEvent(new MessageEvent('message', { data })); }`,
        `for (const one of ${JSON.stringify(show.press ?? [])}) { document.querySelector(one).click(); }`,
        ...(show.type === undefined ? [] : [`{ const e = document.querySelector(${JSON.stringify(show.type[0])}); e.value = ${JSON.stringify(show.type[1])}; e.dispatchEvent(new Event('input')); }`]),
        `for (const one of ${JSON.stringify(show.without ?? [])}) { document.querySelectorAll(one).forEach((e) => e.remove()); }`,
        `for (const one of ${JSON.stringify(show.lit ?? [])}) { const e = document.querySelector(one); if (!e) { throw new Error('nothing to mark: ' + one); } e.classList.add('lit'); }`,
      ].join('\n');
      const body = /<body>([\s\S]*?)<script/.exec(shell)?.[1] ?? '';

      return documentOf(`${show.head ?? ''}${body}${show.over ?? ''}`, { css: [...shell.matchAll(/<link rel="stylesheet" nonce="[^"]+" href="([^"]+)">/g)].map((found) => read(found[1] ?? '')).join('\n'), script, side: show.side === true });
    },
  };
}

/** A frame that is drawn by hand: a terminal, the status bar, a notification. */
export function drawnFrame(body: string, ms?: number): Frame {
  return { ms, html: () => documentOf(body, { css: '', script: '', side: false }) };
}

function documentOf(body: string, { css, script, side }: { readonly css: string; readonly script: string; readonly side: boolean }): string {
  const theme = Object.entries(THEME).map(([name, value]) => `--vscode-${name}: ${value};`).join(' ');
  const ground = side ? '#181818' : '#1f1f1f';

  return `<!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><style>:root { ${theme} --stage: ${ground}; } body { background: ${ground}; color: #ccc; font: 13px "Segoe UI", "Noto Sans", sans-serif; }\n${css}\n${STAGE_CSS}</style></head>`
    + `<body><div class="stage">${body}</div><script>(function () {\n${script.replace(/<\/script/g, '<\\/script')}\n})();</script></body></html>`;
}

const ICONS: Readonly<Record<string, string>> = {
  refresh: '<path d="M13 8a5 5 0 1 1-1.5-3.6M13 2v3h-3"/>', machines: '<path d="M4.5 10.5H4a2.6 2.6 0 0 1-.2-5.2A4 4 0 0 1 11.5 5 2.8 2.8 0 0 1 12 10.5h-.5M8 7.5V14M5.8 11.8 8 14l2.2-2.2"/>',
  settings: '<circle cx="8" cy="8" r="2"/><path d="M8 1.8v2M8 12.2v2M1.8 8h2M12.2 8h2M3.6 3.6 5 5M11 11l1.4 1.4M12.4 3.6 11 5M5 11l-1.4 1.4"/>',
  logs: '<path d="M2.5 2.5h11v11h-11zM5 5.5h6M5 8h6M5 10.5h3.5"/>', database: '<ellipse cx="8" cy="3.8" rx="5" ry="1.9"/><path d="M3 3.8v8.4c0 1 2.2 1.9 5 1.9s5-.9 5-1.9V3.8M3 8c0 1 2.2 1.9 5 1.9S13 9 13 8"/>',
  help: '<g stroke="#E3B341"><circle cx="8" cy="8" r="6.3"/><path d="M6 6.3a2.1 2.1 0 1 1 3.1 1.9c-.8.5-1.1.9-1.1 1.8M8 12v.4"/></g>',
};

/** The title row of the side panel, with the icon `lit` marked. */
export function sideHead(lit = ''): string {
  return `<div class="titlebar"><b>AI OS CARE</b>${Object.entries(ICONS).map(([id, path]) => `<span${id === lit ? ' class="lit"' : ''}><svg viewBox="0 0 16 16" fill="none" stroke="#cccccc" stroke-width="1.2">${path}</svg></span>`).join('')}</div>`;
}

export function tabHead(title: string): string {
  return `<div class="tab">${escaped(title)}</div>`;
}

export function question(message: string, detail: string, buttons: readonly string[]): string {
  return `<div class="veil"><div class="modal"><b>${escaped(message)}</b><p>${escaped(detail)}</p><div>${buttons.map((label, i) => `<span class="fake${i === 0 ? ' main' : ''}">${escaped(label)}</span>`).join('')}</div></div></div>`;
}
