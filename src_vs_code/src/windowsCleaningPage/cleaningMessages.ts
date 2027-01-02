/** The closed set of messages that the page "Cleaning on Windows" may send. None has a value: what is read, asked and started is the host's. */

const TYPES = ['ready', 'refresh', 'settings', 'runs', 'look', 'install', 'run', 'remove'] as const;

export type CleaningMessage = (typeof TYPES)[number];

/** The type of the message, or `undefined` for anything else, which starts nothing. */
export function parseCleaningMessage(raw: unknown): CleaningMessage | undefined {
  const message = Object(raw) as { readonly type?: unknown };

  return Object.keys(message).length === 1 ? TYPES.find((type) => type === message.type) : undefined;
}
