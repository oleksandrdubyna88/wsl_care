import { articleIdOf, languageOf, type ArticleId, type Language } from './catalog';

/** The closed set of messages that the help page may send. */
export type HelpMessage =
  | { readonly type: 'ready' | 'copyAll' }
  | { readonly type: 'language'; readonly language: Language }
  | { readonly type: 'copy'; readonly id: ArticleId };

type Raw = Readonly<Record<string, unknown>>;

const BARE: Readonly<Record<string, HelpMessage>> = { ready: { type: 'ready' }, copyAll: { type: 'copyAll' } };

function languageMessage(value: unknown): HelpMessage | undefined {
  const language = languageOf(value);

  return language === undefined ? undefined : { type: 'language', language };
}

function copyMessage(value: unknown): HelpMessage | undefined {
  const id = articleIdOf(value);

  return id === undefined ? undefined : { type: 'copy', id };
}

/** The message, or `undefined` for anything else, which starts nothing. */
export function parseHelpMessage(raw: unknown): HelpMessage | undefined {
  const { type, language, id } = Object(raw) as Raw;
  if (type === 'language') {
    return languageMessage(language);
  }

  return type === 'copy' ? copyMessage(id) : Object.entries(BARE).find(([name]) => name === type)?.[1];
}
