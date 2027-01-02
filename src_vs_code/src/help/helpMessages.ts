import { articleIdOf, languageOf, type ArticleId, type Language } from './catalog';

/** The closed set of messages that the help page may send. */
export type HelpMessage =
  | { readonly type: 'ready' | 'opened' | 'copyAll' }
  | { readonly type: 'language'; readonly language: Language }
  | { readonly type: 'copy'; readonly id: ArticleId };

type Raw = Readonly<Record<string, unknown>>;

const BARE: Readonly<Record<string, HelpMessage>> = { ready: { type: 'ready' }, opened: { type: 'opened' }, copyAll: { type: 'copyAll' } };

function languageMessage(value: unknown): HelpMessage | undefined {
  const language = languageOf(value);

  return language === undefined ? undefined : { type: 'language', language };
}

function copyMessage(value: unknown): HelpMessage | undefined {
  const id = articleIdOf(value);

  return id === undefined ? undefined : { type: 'copy', id };
}

/** What each message with one more field makes of that field. */
const FIELDS: Readonly<Record<string, (raw: Raw) => HelpMessage | undefined>> = {
  'language,type': (raw) => (raw.type === 'language' ? languageMessage(raw.language) : undefined),
  'id,type': (raw) => (raw.type === 'copy' ? copyMessage(raw.id) : undefined),
  type: (raw) => Object.entries(BARE).find(([name]) => name === raw.type)?.[1],
};

/** The message, or `undefined` for anything else, also one with a field too many: it starts nothing. */
export function parseHelpMessage(raw: unknown): HelpMessage | undefined {
  const message = Object(raw) as Raw;

  return FIELDS[Object.keys(message).sort().join(',')]?.(message);
}
