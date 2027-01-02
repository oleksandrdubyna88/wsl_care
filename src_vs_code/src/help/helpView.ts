import { GROUPS, LANGUAGES, PICTURES, type ArticleId, type GroupId, type HelpBody, type HelpTexts, type HelpWords, type Language } from './catalog';
import { blocksOf, plainText, spansOf, type Block, type Span } from './helpText';

/** What the host posts to the help page (`media/help.js`): every article in one language, so the search and the links need no answer of the host. Pure. */

export interface HelpPart {
  readonly title: string;
  readonly blocks: readonly Block[];
}

export interface HelpCaseView {
  readonly see: readonly Block[];
  readonly why: readonly Block[];
  readonly act: readonly Block[];
}

export interface HelpArticleView {
  readonly id: ArticleId;
  readonly title: string;
  readonly parts: readonly HelpPart[];
  readonly cases: readonly HelpCaseView[];
  readonly pictures: readonly { readonly url: string; readonly caption: readonly Span[] }[];
  /** What the search looks through, in lower case. */
  readonly words: string;
}

export interface HelpView {
  readonly words: HelpWords;
  readonly languages: readonly { readonly id: Language; readonly name: string; readonly chosen: boolean }[];
  readonly groups: readonly { readonly title: string; readonly articles: readonly HelpArticleView[] }[];
  /** The article to show, or `''` for the contents. A page that is open keeps its own place. */
  readonly open: ArticleId | '';
}

function partsOf(words: HelpWords, { what, why, setup, use }: HelpBody): readonly HelpPart[] {
  return [[words.what, what], [words.why, why], [words.setup, setup], [words.use, use]]
    .flatMap(([title, text]) => (title === undefined || text === undefined || text === '' ? [] : [{ title, blocks: blocksOf(text) }]));
}

function searched({ title, what, why, setup, use, cases, pictures }: HelpBody): string {
  return [title, what, why, setup, use, ...pictures, ...cases.flatMap((one) => [one.see, one.why, one.act])].map(plainText).join(' ').toLowerCase();
}

function articleView(id: ArticleId, { words, articles }: HelpTexts, urlOf: (file: string) => string): HelpArticleView {
  const body = articles[id];

  return {
    id, title: body.title, parts: partsOf(words, body),
    cases: body.cases.map(({ see, why, act }) => ({ see: blocksOf(see), why: blocksOf(why), act: blocksOf(act) })),
    pictures: PICTURES[id].map((file, i) => ({ url: urlOf(`help/${file}`), caption: spansOf(body.pictures[i] ?? '') })),
    words: searched(body),
  };
}

/** What the page shows now: the texts of `language`, and the article to open. */
export interface HelpPlace {
  readonly texts: HelpTexts;
  readonly language: Language;
  readonly open: ArticleId | '';
}

export function helpView({ texts, language, open }: HelpPlace, urlOf: (file: string) => string): HelpView {
  const { words, groups } = texts;

  return {
    words, open,
    languages: (Object.entries(LANGUAGES) as [Language, string][]).map(([id, name]) => ({ id, name, chosen: id === language })),
    groups: (Object.keys(GROUPS) as GroupId[]).map((group) => ({ title: groups[group], articles: GROUPS[group].map((id) => articleView(id, texts, urlOf)) })),
  };
}
