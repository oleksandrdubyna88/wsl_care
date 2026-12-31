import type { StatusAnswer, Verdict } from '../client/outcome';
import { age, safeText } from '../panel/format';
import { at } from '../panel/jsonPath';
import type { ViewLevel, ViewRow, ViewSection } from '../panel/view';
import type { ServerState } from './serversHost';

/**
 * The panel's *Servers* section and the status bar's mark, from the servers' states. A server that never answered says why; one
 * that answered before keeps its figures with their age. Pure.
 */

const HEADERS: readonly string[] = ['Check', 'State', 'Value', 'Why'];
const RANK: Readonly<Record<Verdict['level'], number>> = { ok: 0, unknown: 1, warn: 2, critical: 3 };

/** What only a WSL distribution has: on a server these say nothing (#255 takes them out of the daemon's answer). */
const WSL_ONLY = /^(wslconfig\.|host\.|clock\.(drift|timeService|reference|fight)$|disk\.(vhdx|hostFree|volumeFree)|systemd\.wslPro$)/;

function verdictsOf(answer: StatusAnswer): readonly Verdict[] {
  return (answer.verdicts ?? []).filter((v) => !WSL_ONLY.test(v.id));
}

function worst(answer: StatusAnswer): ViewLevel {
  const levels = verdictsOf(answer).map((v) => v.level).filter((level) => level !== 'unknown');

  return levels.length === 0 ? 'unknown' : levels.reduce((a, b) => (RANK[b] > RANK[a] ? b : a));
}

function figure(body: unknown, path: string, field: string, show: (n: number) => string): string {
  const n = at(at(body, path), field);

  return typeof n === 'number' ? show(n) : '?';
}

function versionText(answer: StatusAnswer): string {
  return answer.productVersion === undefined ? 'version not known' : safeText(answer.productVersion.replace(/\+.*$/, ''));
}

function figures(answer: StatusAnswer): string {
  const used = figure(answer.body, 'vm.memory.availablePercent', 'value', (v) => String(Math.round(100 - v)));
  const swap = figure(answer.body, 'vm.memory.swapUsed', 'bytes', (b) => (b / 1024 ** 3).toFixed(1));
  const disk = verdictsOf(answer).find((v) => v.id === 'disk.root')?.value ?? '?';

  return `RAM ${used}% · swap ${swap}G · disk ${safeText(disk)} · daemon ${versionText(answer)}`;
}

function findings(answer: StatusAnswer): ViewRow['items'] {
  return verdictsOf(answer)
    .filter((v) => v.level === 'warn' || v.level === 'critical')
    .sort((a, b) => RANK[b.level] - RANK[a.level])
    .map((v) => [safeText(v.id), v.level, safeText(v.value ?? ''), safeText(v.reason ?? '')]);
}

const WORDS: Readonly<Record<ViewLevel, string>> = { none: '', ok: 'ok', warn: 'warning', critical: 'critical', unknown: 'state not known' };

function answeredRow(state: ServerState, good: NonNullable<ServerState['good']>, now: number): Omit<ViewRow, 'id' | 'label'> {
  const answer = good.read.answer;
  const level = worst(answer);
  const when = age(Math.max(0, now - good.at) / 1000);
  const items = findings(answer);
  const seen = `${WORDS[level]} · ${figures(answer)}`;
  const table = { headers: items.length === 0 ? [] : HEADERS, items };

  return state.failure === undefined
    ? { value: `${seen} · ${when}`, state: 'value', level, ...table }
    : { value: `not read now: ${state.failure} · last seen ${when}: ${seen}`, state: 'blocked', level: 'unknown', ...table };
}

function silentRow(state: ServerState): Omit<ViewRow, 'id' | 'label'> {
  return state.failure === undefined
    ? { value: 'checking…', state: 'checking', level: 'none', headers: [], items: [] }
    : { value: state.failure, state: 'blocked', level: 'unknown', headers: [], items: [] };
}

function rowOf(state: ServerState, now: number): ViewRow {
  return { id: `server:${state.alias}`, label: state.alias, ...(state.good === undefined ? silentRow(state) : answeredRow(state, state.good, now)) };
}

/** The section, or nothing when no server is set. */
export function serversSection(states: readonly ServerState[], now: number): readonly ViewSection[] {
  return states.length === 0 ? [] : [{ id: 'servers', title: 'Servers', rows: states.map((state) => rowOf(state, now)) }];
}

export interface ServersBarMark {
  readonly text: string;
  readonly level: 'none' | 'critical';
  readonly lines: readonly string[];
}

/** Only a server that answered its NEWEST read and is critical shows in the status bar. */
export function serversMark(states: readonly ServerState[]): ServersBarMark {
  const names = states.filter((s) => s.failure === undefined && s.good !== undefined && worst(s.good.read.answer) === 'critical').map((s) => s.alias);

  return names.length === 0
    ? { text: '', level: 'none', lines: [] }
    : { text: ` · ${names.length === 1 ? names[0] : `${names.length} servers`}: critical`, level: 'critical', lines: names.map((name) => `${name}: critical`) };
}
