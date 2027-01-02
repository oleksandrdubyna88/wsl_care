import { failureText } from '../failureText';
import type { StatusAnswer, VerbOutcome, Verdict } from '../client/outcome';
import { age, safeText } from '../panel/format';
import { at } from '../panel/jsonPath';
import type { PanelView, ViewLevel, ViewRow, ViewSection } from '../panel/view';
import { buildServerPage } from '../panel/viewModel';
import { EMPTY } from '../state/outcomeStore';
import type { ServerState } from './serversHost';
import type { ServerRead } from './sshStatus';

/**
 * One server's page and the status bar's mark, from the servers' states. A server that never answered says why; one that
 * answered before keeps its figures with their age. Pure.
 */

const HEADERS: readonly string[] = ['Check', 'State', 'Value', 'Why'];
const RANK: Readonly<Record<Verdict['level'], number>> = { ok: 0, unknown: 1, warn: 2, critical: 3 };

export const WORDS: Readonly<Record<ViewLevel, string>> = { none: '', ok: 'ok', warn: 'warning', critical: 'critical', unknown: 'state not known' };

/** What only a WSL distribution has. The daemon leaves these out on a server itself since 0.7.0 (`HostKinds.WslOnly`); an older one does not. */
const WSL_ONLY = /^(wslconfig\.|host\.(commit|compression)$|clock\.(drift|timeService|reference)$|disk\.(vhdx|hostFree|volumeFree|wslc|physical|events)|gpu\.adapters$|systemd\.wslPro$)/;

export function ofServer(verdicts: readonly Verdict[]): readonly Verdict[] {
  return verdicts.filter((v) => !WSL_ONLY.test(v.id));
}

/** The worst known level; no known verdict is "unknown", never "ok". */
export function levelOf(verdicts: readonly Verdict[], server = false): ViewLevel {
  const levels = (server ? ofServer(verdicts) : verdicts).map((v) => v.level).filter((level) => level !== 'unknown');

  return levels.length === 0 ? 'unknown' : levels.reduce((a, b) => (RANK[b] > RANK[a] ? b : a));
}

function figure(body: unknown, path: string, field: string, show: (n: number) => string): string {
  const n = at(at(body, path), field);

  return typeof n === 'number' ? show(n) : '?';
}

/** "RAM 41% · swap 0.0G · disk 70.8 %". */
export function figures(answer: StatusAnswer): string {
  const used = figure(answer.body, 'vm.memory.availablePercent', 'value', (v) => String(Math.round(100 - v)));
  const swap = figure(answer.body, 'vm.memory.swapUsed', 'bytes', (b) => (b / 1024 ** 3).toFixed(1));
  const disk = (answer.verdicts ?? []).find((v) => v.id === 'disk.root')?.value ?? '?';

  return `RAM ${used}% · swap ${swap}G · disk ${safeText(disk)}`;
}

/** The verdicts that ask for attention, the worst first. */
export function findingsOf(verdicts: readonly Verdict[]): readonly Verdict[] {
  return verdicts.filter((v) => v.level === 'warn' || v.level === 'critical').sort((a, b) => RANK[b.level] - RANK[a.level]);
}

function findingsSection(answer: StatusAnswer): ViewSection {
  const items = findingsOf(ofServer(answer.verdicts ?? [])).map((v) => [safeText(v.id), v.level, safeText(v.value ?? ''), safeText(v.reason ?? '')]);
  const row: ViewRow = { id: 'server.findings', label: 'Findings', value: String(items.length), state: 'value', level: levelOf(answer.verdicts ?? [], true), headers: items.length === 0 ? [] : HEADERS, items };

  return { id: 'server-findings', title: 'Findings', rows: [row] };
}

type Reading = Pick<ServerState, 'alias' | 'good' | 'failure'>;

function noAnswer(state: Reading): VerbOutcome | undefined {
  return state.failure === undefined ? undefined : { kind: 'serverFailed', verb: 'status', server: state.alias, reason: state.failure };
}

/** A server's reading in the shape the shared views take: its alias stands where a distribution's name stands. `undefined` before its first read ended. */
export function outcomeOf(state: Reading): VerbOutcome | undefined {
  return state.good === undefined ? noAnswer(state) : outcomeOfRead(state.alias, state.good.read);
}

export function outcomeOfRead(server: string, read: ServerRead): VerbOutcome {
  return read.kind === 'failed'
    ? { kind: 'serverFailed', verb: 'status', server, reason: read.reason }
    : { kind: 'answered', verb: 'status', distro: server, answer: read.answer, daemonVersion: read.version ?? { kind: 'notRead', reason: 'no version' } };
}

/** What the NEWEST read ended in: old figures may be shown, but no action starts from them. */
export function newestOf(state: Reading): VerbOutcome | undefined {
  return noAnswer(state) ?? outcomeOf(state);
}

function sentenceOf(state: ServerState, now: number): string {
  if (state.good === undefined) {
    return state.failure ?? 'Asking the server…';
  }

  return state.failure === undefined ? '' : `Not read now: ${state.failure}. These figures are from ${age(Math.max(0, now - state.good.at) / 1000)}.`;
}

/** Why a server's figures are missing or old; empty while the newest read is good. */
export function serverNotice(state: ServerState, now: number): Pick<PanelView, 'notice' | 'noticeLevel'> {
  return { notice: sentenceOf(state, now), noticeLevel: state.failure === undefined ? 'none' : 'warn' };
}

/** The rows of a failed `preview` say only that it failed; the reason stands once, above them. */
function pageNotice(state: ServerState, now: number, preview: VerbOutcome | undefined): Pick<PanelView, 'notice' | 'noticeLevel'> {
  const ofStatus = serverNotice(state, now);

  return ofStatus.notice === '' && preview !== undefined && preview.kind !== 'answered'
    ? { notice: `Docker and the cleanups were not read. ${failureText(preview).sentence}`, noticeLevel: 'warn' }
    : ofStatus;
}

/**
 * The *Now* page of one server: its findings, then the sections that a Linux server has. No button acts on it. `preview` is what its session
 * read last: what a cleanup would free, and the containers.
 */
export function serverPage(state: ServerState, now: number, preview: VerbOutcome | undefined): PanelView {
  const findings = state.good === undefined ? [] : [findingsSection(state.good.read.answer)];

  return buildServerPage(state.alias, pageNotice(state, now, preview), { ...EMPTY, status: outcomeOf(state), preview }, findings);
}

interface ServersBarMark {
  readonly text: string;
  readonly level: 'none' | 'critical';
  readonly lines: readonly string[];
}

/** Only a server that answered its NEWEST read and is critical shows in the status bar. */
export function serversMark(states: readonly ServerState[]): ServersBarMark {
  const names = states.filter((s) => s.failure === undefined && s.good !== undefined && levelOf(s.good.read.answer.verdicts ?? [], true) === 'critical').map((s) => s.alias);

  return names.length === 0
    ? { text: '', level: 'none', lines: [] }
    : { text: ` · ${names.length === 1 ? names[0] : `${names.length} servers`}: critical`, level: 'critical', lines: names.map((name) => `${name}: critical`) };
}
