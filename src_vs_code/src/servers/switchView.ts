import type { ViewLevel } from '../panel/view';
import { capital } from '../text/format';
import { machineKeyOf, recordKeyOf, WINDOWS_KEY, WINDOWS_NAME, type Machine, type MachineKey, type RecordKey } from './machines';

/** The machine switch (`media/machines.js`): what the host posts to it, and the closed set of messages that it sends. Pure. */

export type LogsTab = 'now' | 'history';

/** The state of a machine as the kit's status mark: a tone for the colour and the sign, and the word, because a colour alone says nothing. */
interface Mark {
  readonly tone: 'neutral' | 'ok' | 'warning' | 'critical';
  readonly word: string;
}

interface SwitchRow {
  readonly key: MachineKey | RecordKey | typeof WINDOWS_KEY;
  readonly name: string;
  /** What it is: this PC, a server, or only its saved runs. */
  readonly kind: string;
  /** Absent for a machine whose state is not on the page: Windows, and one that only the log database has. */
  readonly mark?: Mark;
  readonly selected: boolean;
}

export interface SwitchView {
  readonly machines: readonly SwitchRow[];
  /** The chosen machine: its name, what it is, and one line that says what happens with it now. */
  readonly name: string;
  readonly kind: string;
  readonly line: string;
  /** `''` in the side panel, which has no tabs and offers *Open in Logs* there. */
  readonly tab: LogsTab | '';
  readonly tabs: readonly { readonly id: LogsTab; readonly label: string }[];
}

export type SwitchMessage = { readonly type: 'machine'; readonly key: MachineKey } | { readonly type: 'recorded'; readonly key: RecordKey } | { readonly type: typeof WINDOWS_KEY } | { readonly type: 'tab'; readonly tab: LogsTab } | { readonly type: 'openLogs' };

const TABS: readonly { readonly id: LogsTab; readonly label: string }[] = [{ id: 'now', label: 'Now' }, { id: 'history', label: 'History' }];

/** Nothing in a row depends on the choice: words that changed with it moved the rows under the pointer. */
const MARKS: Readonly<Record<ViewLevel, Mark>> = {
  none: { tone: 'neutral', word: 'not read' }, unknown: { tone: 'neutral', word: 'unknown' },
  ok: { tone: 'ok', word: 'ok' }, warn: { tone: 'warning', word: 'warning' }, critical: { tone: 'critical', word: 'critical' },
};

const NO_MACHINE = { name: '', kind: '', line: '' };

export function switchView(machines: readonly Machine[], key: MachineKey, tab?: LogsTab): SwitchView {
  const { name, kind, line } = machines.find((m) => m.key === key) ?? NO_MACHINE;

  return {
    machines: machines.map((m) => ({ key: m.key, name: m.name, kind: m.kind, mark: MARKS[m.level], selected: m.key === key })),
    name, kind, line, tab: tab ?? '', tabs: tab === undefined ? [] : TABS,
  };
}

/** What a machine without *Now* has. */
const HISTORY_ALONE = { tab: 'history', tabs: TABS.filter(({ id }) => id === 'history') } as const;

const WINDOWS_ROW = { key: WINDOWS_KEY, name: WINDOWS_NAME, kind: 'this PC' } as const;
const WINDOWS_LINE = 'What was cleaned on Windows. It has no view Now';

/** With Windows after this WSL, on the Logs page alone. It is always there, also before anything was recorded, and has its history and no *Now*. */
export function withWindows(view: SwitchView, chosen: boolean): SwitchView {
  const listed = view.machines.map((machine) => ({ ...machine, selected: machine.selected && !chosen }));
  const machines = [...listed.slice(0, 1), { ...WINDOWS_ROW, selected: chosen }, ...listed.slice(1)];

  return chosen ? { machines, name: WINDOWS_NAME, kind: WINDOWS_ROW.kind, line: WINDOWS_LINE, ...HISTORY_ALONE } : { ...view, machines };
}

const SAVED_RUNS = 'saved runs';

/** With the machines that only the log database has: the chosen one has its history and no *Now*. */
export function withRecorded(view: SwitchView, records: readonly { readonly key: RecordKey; readonly name: string }[], chosen?: { readonly key: RecordKey; readonly name: string; readonly line: string }): SwitchView {
  const machines = [
    ...view.machines.map((machine) => ({ ...machine, selected: machine.selected && chosen === undefined })),
    ...records.map(({ key, name }) => ({ key, name, kind: SAVED_RUNS, selected: key === chosen?.key })),
  ];

  return chosen === undefined ? { ...view, machines } : { machines, name: chosen.name, kind: SAVED_RUNS, line: capital(chosen.line), ...HISTORY_ALONE };
}

function recordedMessage(value: unknown): SwitchMessage | undefined {
  const key = recordKeyOf(value);

  return key === undefined ? undefined : { type: 'recorded', key };
}

/** The choice of the machine with that key. */
export function machineMessage(value: unknown): SwitchMessage | undefined {
  if (value === WINDOWS_KEY) {
    return { type: WINDOWS_KEY };
  }
  const key = machineKeyOf(value);

  return key === undefined ? recordedMessage(value) : { type: 'machine', key };
}

type Raw = Readonly<Record<string, unknown>>;

const READERS: Readonly<Record<string, { readonly keys: number; readonly read: (raw: Raw) => SwitchMessage | undefined }>> = {
  machine: { keys: 2, read: (raw) => machineMessage(raw.key) },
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
