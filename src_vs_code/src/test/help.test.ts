import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { ARCHIVE_LABELS } from '../archive/archiveView';
import { ARTICLE_IDS, chosenLanguage, GROUPS, LANGUAGES, PICTURES, type ArticleId, type HelpBody, type HelpTexts, type Language } from '../help/catalog';
import { parseHelpMessage } from '../help/helpMessages';
import { helpView } from '../help/helpView';
import { helpDocument } from '../help/markdown';
import { CLEANING_BUTTONS } from '../windowsCleaningPage/cleaningViewModel';
import { TASKS_LABELS } from '../windowsTasks/tasksView';
import { GUARD_LABELS } from '../windowsTime/guardState';
import { Element, runPageScript, type Page, type Wider } from './support/pageHarness';
import { EXTENSION_ROOT } from './support/paths';
import { additional, critical } from './support/suites';

/** The help (#319): five languages with the same articles, every picture there and free of hidden texts, and the page that shows them. */

const HELP = join(EXTENSION_ROOT, 'media', 'help');
const CODES = Object.keys(LANGUAGES) as Language[];
const WIDER: Wider = { tags: ['SELECT', 'OPTION', 'IMG', 'A', 'CODE', 'PRE', 'FIGURE', 'FIGCAPTION'], attributes: ['src', 'alt', 'href', 'placeholder', 'value', 'lang', 'tabindex', 'aria-live'], events: ['change'] };

function json(file: string): unknown {
  return JSON.parse(readFileSync(file, 'utf8'));
}

function textsOf(language: Language): HelpTexts {
  return json(join(HELP, `${language}.json`)) as HelpTexts;
}

const ENGLISH = textsOf('en');

/** What a translation must not change: the product's own words, the commands and the targets of the links. */
function marksOf({ what, why, setup, use, cases, pictures }: HelpBody): readonly string[] {
  const text = [what, why, setup, use, ...pictures, ...cases.flatMap((one) => [one.see, one.why, one.act])].join('\n');

  return [...text.matchAll(/```[^]*?```|`[^`\n]+`|\]\([^)]+\)/g)].map(([mark]) => mark).sort();
}

/** Which parts of an article have a text, and how many whole cases and captions it has. */
function shapeOf({ title, what, why, setup, use, cases, pictures }: HelpBody): unknown {
  return {
    parts: [title, what, why, setup, use].map(Boolean), cases: cases.filter(({ see, why: cause, act }) => see && cause && act).length,
    pictures: pictures.filter(Boolean).length,
  };
}

critical('every language has every article with the same parts, product texts, commands and links as the English one', () => {
  for (const language of CODES) {
    const texts = textsOf(language);
    assert.deepEqual(Object.keys(texts.words), Object.keys(ENGLISH.words), language);
    assert.ok([...Object.values(texts.words), ...Object.values(texts.groups)].every(Boolean), language);
    assert.deepEqual(Object.keys(texts.groups).sort(), Object.keys(GROUPS).sort(), language);
    assert.deepEqual(Object.keys(texts.articles).sort(), [...ARTICLE_IDS].sort(), language);
    for (const id of ARTICLE_IDS) {
      assert.deepEqual(shapeOf(texts.articles[id]), shapeOf(ENGLISH.articles[id]), `${language} ${id}`);
      assert.deepEqual(marksOf(texts.articles[id]), marksOf(ENGLISH.articles[id]), `${language} ${id}`);
    }
  }
});

critical('every link of the help names an article, every picture is there, and no picture is left over', () => {
  const links = [...JSON.stringify(ENGLISH).matchAll(/\]\(#([\w-]+)\)/g)].map(([, id]) => id ?? '');
  assert.deepEqual(links.filter((id) => !(ARTICLE_IDS as readonly string[]).includes(id)), []);
  assert.deepEqual(readdirSync(HELP).filter((file) => !file.endsWith('.json')).sort(), Object.values(PICTURES).flat().sort());
  const packaged = readFileSync(join(EXTENSION_ROOT, 'vsix-files.txt'), 'utf8').split(/\r?\n/).filter((line) => line.startsWith('media/help/')).map((line) => line.slice('media/help/'.length));
  assert.deepEqual(packaged.sort(), readdirSync(HELP).sort(), 'vsix-files.txt names every file of the help');
  for (const id of ARTICLE_IDS) {
    const { cases, pictures } = ENGLISH.articles[id];
    assert.equal(pictures.filter(Boolean).length, PICTURES[id].length, id);
    assert.ok(cases.every(({ see, why, act }) => see && why && act), id);
  }
});

critical('the English help names every setting, every action and every button of the Windows parts and the archive', () => {
  const { properties } = (json(join(EXTENSION_ROOT, 'package.json')) as { contributes: { configuration: { properties: object } } }).contributes.configuration;
  const { ids } = json(join(EXTENSION_ROOT, '..', 'contracts', 'actions.json')) as { ids: readonly string[] };
  const text = Object.values(ENGLISH.articles).map((body) => JSON.stringify(body)).join('\n');
  const named = [...Object.keys(properties), ...ids].map((name) => `\`${name}\``).concat(Object.values({ ...TASKS_LABELS, ...GUARD_LABELS, ...ARCHIVE_LABELS }).concat(Object.values(CLEANING_BUTTONS).map(({ label }) => label), 'Look first', 'Cleaning on Windows…', 'Runs on Windows in Logs…').map((label) => `**${label}**`));

  assert.deepEqual(named.filter((name) => !text.includes(name)), []);
});

function chunksOf(png: Buffer): readonly string[] {
  const names: string[] = [];
  for (let at = 8; at < png.length; at += png.readUInt32BE(at) + 12) {
    names.push(png.toString('latin1', at + 4, at + 8));
  }

  return names;
}

/** Where the sub-blocks of a GIF that start at `at` end. */
function afterBlocks(gif: Buffer, at: number): number {
  let end = at;
  while (gif.readUInt8(end) !== 0) {
    end += gif.readUInt8(end) + 1;
  }

  return end + 1;
}

/** The bytes of a colour table, by the flags of its header. */
function tableSize(flags: number): number {
  return (flags & 0x80) === 0 ? 0 : 3 << ((flags & 7) + 1);
}

/** The extension blocks: f9 is the time of a frame, NETSCAPE2.0 the repetition, fe a comment, 01 a text, and any other name data of a program. */
function extensionsOf(gif: Buffer): readonly string[] {
  const labels: string[] = [];
  let at = 13 + tableSize(gif.readUInt8(10));
  while (gif.readUInt8(at) !== 0x3b) {
    if (gif.readUInt8(at) === 0x21) {
      const label = gif.toString('hex', at + 1, at + 2);
      labels.push(label === 'ff' ? gif.toString('latin1', at + 3, at + 14) : label);
      at = afterBlocks(gif, at + 2);
    } else {
      at = afterBlocks(gif, at + 11 + tableSize(gif.readUInt8(at + 9)));
    }
  }

  return labels;
}

const SEEN_ONLY: Readonly<Record<string, readonly string[]>> = { png: ['IHDR', 'PLTE', 'tRNS', 'sRGB', 'gAMA', 'pHYs', 'sBIT', 'IDAT', 'IEND'], gif: ['f9', 'NETSCAPE2.0'] };

critical('no picture carries a hidden text: a PNG has no text chunk, a GIF no comment', () => {
  for (const file of Object.values(PICTURES).flat()) {
    const bytes = readFileSync(join(HELP, file));
    const parts = file.endsWith('.png') ? chunksOf(bytes) : extensionsOf(bytes);
    assert.ok(parts.length > 0, file);
    assert.deepEqual(parts.filter((part) => !SEEN_ONLY[file.slice(-3)]?.includes(part)), [], file);
  }
});

critical('the language is the chosen one, else the one of VS Code, else English', () => {
  assert.deepEqual([chosenLanguage('de', 'ru'), chosenLanguage('auto', 'es-419'), chosenLanguage('auto', 'uk'), chosenLanguage('auto', 'ja'), chosenLanguage('toString', 'fr')], ['de', 'es', 'uk', 'en', 'en']);
});

critical('docs/help.md is the English help of now (node scripts/help-doc.mjs writes it)', () => {
  assert.equal(readFileSync(join(EXTENSION_ROOT, '..', 'docs', 'help.md'), 'utf8'), helpDocument(ENGLISH));
});

// ---- The page ----

const ROOT = new Map<Page, Element>();

function opened(state?: unknown): Page {
  const root = new Element('MAIN');
  const page = runPageScript(readFileSync(join(EXTENSION_ROOT, 'media', 'help.js'), 'utf8'), { help: root }, { ...WIDER, state });
  ROOT.set(page, root);

  return page;
}

function all(page: Page, selector: string): readonly Element[] {
  return ROOT.get(page)?.all(selector) ?? [];
}

function show(page: Page, language: Language, open: ArticleId | '' = ''): void {
  page.message({ type: 'help', view: helpView({ texts: textsOf(language), language, open }, (file) => `vscode-resource:${file}`) });
}

/** The ids of the articles that the page lists now. */
function listed(page: Page): readonly (string | undefined)[] {
  return all(page, 'ul[data-contents]').flatMap((list) => list.all('button[data-link]')).map((button) => button.dataset.link);
}

function search(page: Page, text: string): readonly (string | undefined)[] {
  const box = all(page, 'div[data-help-head]')[0]?.children[0];
  assert.ok(box !== undefined);
  page.type(box, text);

  return listed(page);
}

function titleOf(page: Page): string | undefined {
  return all(page, 'div[data-body]')[0]?.children.find(({ tagName }) => tagName === 'H1')?.textContent;
}

function notice(page: Page): string | undefined {
  return all(page, 'p[data-notice]')[0]?.textContent;
}

function press(page: Page, selector: string): void {
  const button = all(page, selector)[0];
  assert.ok(button !== undefined, selector);
  page.click(button);
}

critical('the page lists every article, and the exact text of an error finds its article in every language', () => {
  for (const language of CODES) {
    const page = opened();
    show(page, language);
    assert.deepEqual(listed(page), ARTICLE_IDS, language);
    assert.ok(search(page, 'The preview kept expiring before it was confirmed').includes('clean'), language);
    assert.ok(search(page, 'the host key CHANGED').includes('ask-ai'), language);
    assert.ok(search(page, 'coai-*').includes('windows-temp'), language);
  }
});

critical('an article opens from the list, a link leads to another one, Back returns, and a change of the language keeps the place', () => {
  const page = opened();
  show(page, 'en');
  press(page, 'button[data-link="clean"]');
  press(page, 'button[data-link="dry-run"]');
  show(page, 'de');
  assert.equal(titleOf(page), textsOf('de').articles['dry-run'].title);
  assert.equal(ROOT.get(page)?.attributes.lang, 'de');
  press(page, 'button[data-back]');
  assert.equal(titleOf(page), textsOf('de').articles.clean.title);
  assert.equal(page.activeElement?.tagName, 'H1', 'the keyboard goes on from the new place');

  const again = opened(page.saved);
  show(again, 'de');
  assert.equal(titleOf(again), textsOf('de').articles.clean.title);
  press(again, 'button[data-back]');
  assert.deepEqual(listed(again), ARTICLE_IDS);
});

critical('an article that the command opened is still there after the page was hidden', () => {
  const page = opened();
  show(page, 'en', 'gpu');
  const again = opened(page.saved);
  show(again, 'en');
  assert.equal(titleOf(again), ENGLISH.articles.gpu.title);
});

critical('the buttons ask the host for one article, for the whole help and for a language', () => {
  const page = opened();
  show(page, 'en', 'ask-ai');
  press(page, 'button[data-copy="copy"]');
  press(page, 'button[data-copy="copyAll"]');
  const list = all(page, 'div[data-help-head]')[0]?.children[1];
  assert.ok(list !== undefined);
  page.choose(list, 'uk');
  assert.equal(notice(page), '', 'nothing is copied until the host says so');
  page.message({ type: 'copied' });
  assert.equal(notice(page), ENGLISH.words.copied);
  const posted = [{ type: 'ready' }, { type: 'opened' }, { type: 'copy', id: 'ask-ai' }, { type: 'copyAll' }, { type: 'language', language: 'uk' }];
  assert.deepEqual(page.posted, posted);
  assert.deepEqual(page.posted.map(parseHelpMessage), posted);
});

additional('a message outside the closed set is nothing, and a search without a hit says so', () => {
  assert.deepEqual([null, 'ready', { type: 'copy', id: '../x' }, { type: 'language', language: 'fr' }, { type: 'run' }, { type: 'copy', id: 'start', more: 1 }].map(parseHelpMessage), Array(6).fill(undefined));
  const page = opened();
  assert.deepEqual(search(page, 'early'), [], 'typing before the texts are there is no error');
  show(page, 'en');
  assert.deepEqual(search(page, 'zzzz'), []);
  assert.equal(notice(page), ENGLISH.words.nothing);
});
