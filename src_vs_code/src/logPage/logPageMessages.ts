import { sourceIdOf, type SourceId } from '../client/storeVerbs';
import type { LogKey } from '../logDatabase/logMachines';
import { machineKeyOf } from '../servers/machines';

/** The closed set of messages that the page "Log database" may send. None holds a path: those come from VS Code's own dialogs. */

const BARE = ['ready', 'refresh', 'move', 'openFolder', 'restore', 'discard', 'choose', 'copy', 'stopSharing', 'openMachines'] as const;

export const HOURS = [0, 6, 24] as const;

export type LogPageMessage =
  | { readonly type: (typeof BARE)[number] }
  | { readonly type: 'hours'; readonly hours: (typeof HOURS)[number] }
  | { readonly type: 'renew'; readonly key: LogKey }
  | { readonly type: 'showRuns'; readonly id: SourceId };

type Raw = Readonly<Record<string, unknown>>;

interface Shape {
  readonly fields: number;
  readonly fits: (raw: Raw) => boolean;
}

const SHAPES: ReadonlyMap<unknown, Shape> = new Map<unknown, Shape>([
  ...BARE.map((type): readonly [unknown, Shape] => [type, { fields: 1, fits: () => true }]),
  ['hours', { fields: 2, fits: ({ hours }) => HOURS.some((known) => known === hours) }],
  ['showRuns', { fields: 2, fits: ({ id }) => sourceIdOf(id) !== undefined }],
  ['renew', { fields: 2, fits: ({ key }) => machineKeyOf(key) !== undefined }],
]);

function fits(raw: Raw): boolean {
  const shape = SHAPES.get(raw.type);

  return shape !== undefined && Object.keys(raw).length === shape.fields && shape.fits(raw);
}

/** The message, or `undefined` for anything else, which starts nothing. */
export function parseLogPageMessage(raw: unknown): LogPageMessage | undefined {
  return fits(Object(raw) as Raw) ? (raw as LogPageMessage) : undefined;
}
