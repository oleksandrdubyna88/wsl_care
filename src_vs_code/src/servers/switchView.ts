import type { ViewLevel } from '../panel/view';
import { machineKeyOf, type Machine, type MachineKey } from './machines';
import { WORDS } from './serversView';

/** The machine switch (`media/machines.js`): what the host posts to it, and the closed set of messages that it sends. Pure. */

export type LogsTab = 'now' | 'history';

export interface SwitchView {
  readonly machines: readonly { readonly key: MachineKey; readonly label: string; readonly level: ViewLevel; readonly selected: boolean }[];
  readonly name: string;
  readonly line: string;
  readonly level: ViewLevel;
  /** `''` in the side panel, which has no tabs and offers *Open in Logs* there. */
  readonly tab: LogsTab | '';
  readonly tabs: readonly { readonly id: LogsTab; readonly label: string; readonly selected: boolean }[];
}

export type SwitchMessage = { readonly type: 'machine'; readonly key: MachineKey } | { readonly type: 'tab'; readonly tab: LogsTab } | { readonly type: 'openLogs' };

const TABS: readonly { readonly id: LogsTab; readonly label: string }[] = [{ id: 'now', label: 'Now' }, { id: 'history', label: 'History' }];

/** Only one machine is open: a problem on another one must show on its button, in words. */
function labelOf(machine: Machine, selected: boolean): string {
  return !selected && (machine.level === 'warn' || machine.level === 'critical') ? `${machine.name} · ${WORDS[machine.level]}` : machine.name;
}

const NO_MACHINE: Pick<Machine, 'name' | 'line' | 'level'> = { name: '', line: '', level: 'none' };

export function switchView(machines: readonly Machine[], key: MachineKey, tab?: LogsTab): SwitchView {
  const { name, line, level } = machines.find((m) => m.key === key) ?? NO_MACHINE;

  return {
    machines: machines.map((m) => ({ key: m.key, label: labelOf(m, m.key === key), level: m.level, selected: m.key === key })),
    name, line, level, tab: tab ?? '', tabs: tab === undefined ? [] : TABS.map((t) => ({ ...t, selected: t.id === tab })),
  };
}

type Raw = Readonly<Record<string, unknown>>;

const READERS: Readonly<Record<string, { readonly keys: number; readonly read: (raw: Raw) => SwitchMessage | undefined }>> = {
  machine: { keys: 2, read: (raw) => { const key = machineKeyOf(raw.key); return key === undefined ? undefined : { type: 'machine', key }; } },
  tab: { keys: 2, read: (raw) => { const tab = TABS.find((t) => t.id === raw.tab); return tab === undefined ? undefined : { type: 'tab', tab: tab.id }; } },
  openLogs: { keys: 1, read: () => ({ type: 'openLogs' }) },
};

function readerOf(raw: Raw): (typeof READERS)[string] | undefined {
  return typeof raw.type === 'string' && Object.hasOwn(READERS, raw.type) ? READERS[raw.type] : undefined;
}

/** The message, or `undefined` for anything outside the closed set. */
export function parseSwitchMessage(value: unknown): SwitchMessage | undefined {
  const raw: Raw = Object(value) === value ? (value as Raw) : {};
  const reader = readerOf(raw);

  return reader !== undefined && Object.keys(raw).length === reader.keys ? reader.read(raw) : undefined;
}
