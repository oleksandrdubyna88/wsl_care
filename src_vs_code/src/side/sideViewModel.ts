import type { StatusAnswer } from '../client/outcome';
import { failureText } from '../failureText';
import { age } from '../panel/format';
import { amount, isJson, text } from '../panel/read';
import { eligibleRows } from '../panel/timerRows';
import type { CleanupControls, GpuView, PanelView } from '../panel/view';
import type { Snapshot } from '../state/outcomeStore';
import { sizeText } from '../text/format';
import { figuresOf } from './figures';
import type { SideCleanup, SideTotals, SideView } from './sideView';
import type { Known, PeriodTotals, Totals } from './totalsHost';

/** The side panel's view of the chosen machine: its figures, and the cleanup with its past. The long lists are on the Logs page. Pure. */

export interface SideInput extends Pick<PanelView, 'notice' | 'noticeLevel' | 'reminders' | 'actions'> {
  readonly server: boolean;
  readonly snapshot: Snapshot;
  readonly controls: CleanupControls;
  readonly totals: Totals;
  readonly gpu: GpuView;
  readonly wallNow: number;
}

const STARTED_BY: Readonly<Record<string, string>> = { manual: 'from the panel', timer: 'by the timer', cli: 'from a terminal' };

function startedBy(trigger: string): string {
  return STARTED_BY[trigger] ?? `by ${trigger}`;
}

function since(instant: string, now: number): string {
  const ms = Date.parse(instant);

  return Number.isFinite(ms) ? age(Math.max(0, now - ms) / 1000) : 'at an unknown time';
}

function lastCheck(check: Totals['lastCheck'], now: number): string {
  if (typeof check === 'object') {
    return `${since(check.startedAt, now)}, ${startedBy(check.trigger)}${check.outcome === 'completed' ? '' : ` — ${check.outcome}`}`;
  }

  return { none: 'none in the last 7 days', notRead: 'not read', asking: '…' }[check ?? 'asking'];
}

function lastCleanup(answer: StatusAnswer | undefined, now: number): string {
  const last = answer?.body.lastCleanup;
  if (!isJson(last)) {
    return 'not read';
  }

  return last.available === false ? 'none yet' : `${since(text(last, 'startedAt'), now)}, ${startedBy(text(last, 'trigger'))}: freed ${sizeText(amount(last, 'freedBytes'))}, ${text(last, 'count')} objects`;
}

function totalsRow(period: string, totals: Known<PeriodTotals>): SideTotals {
  if (typeof totals === 'object') {
    return { period, runs: String(totals.runs), cleanups: String(totals.cleanups), freed: sizeText(totals.freedBytes) };
  }
  const word = totals === undefined ? '…' : 'not read';

  return { period, runs: word, cleanups: word, freed: word };
}

/** Why *Clean…* is greyed while nothing else holds it: what can be cleaned is not known, or there is nothing. */
function nothingToClean({ preview, checking }: Snapshot): string {
  if (preview === undefined || checking) {
    return 'Asking what can be cleaned…';
  }

  return preview.kind === 'answered' ? 'Docker has nothing to clean now. The other cleanups run by the timer.' : `What can be cleaned was not read: ${failureText(preview).sentence}`;
}

function cleanNote(input: SideInput, cleanable: number): string {
  return input.controls.enabled && cleanable === 0 ? nothingToClean(input.snapshot) : '';
}

/** A daemon that did not answer `status` was not asked for its history either. */
function pastOf(input: SideInput, answer: StatusAnswer | undefined): Totals {
  const silent = answer === undefined && input.snapshot.status !== undefined;

  return silent ? { day: 'notRead', week: 'notRead', month: 'notRead', lastCheck: 'notRead', wouldFreeBytes: undefined } : input.totals;
}

function cleanupOf(input: SideInput, answer: StatusAnswer | undefined): SideCleanup {
  const { controls, wallNow } = input;
  const totals = pastOf(input, answer);
  // A server's preview takes up to a minute, and until it is there the figures can be from before a cleanup.
  const cleanRows = input.server && input.snapshot.checking ? [] : eligibleRows(controls, input.snapshot);

  return {
    state: controls.state, stateLevel: controls.stateLevel, reason: controls.reason, check: controls.fullCheck, cleanRows,
    cleanNote: cleanNote(input, cleanRows.length),
    stop: controls.stop, stopText: controls.stopText, results: controls.results,
    lastCheck: lastCheck(totals.lastCheck, wallNow), lastCleanup: lastCleanup(answer, wallNow),
    totals: [totalsRow('24 hours', totals.day), totalsRow('7 days', totals.week), totalsRow('30 days', totals.month)],
  };
}

function statusAnswer(snapshot: Snapshot): StatusAnswer | undefined {
  const { status } = snapshot;

  return status?.kind === 'answered' && status.answer.verb === 'status' ? status.answer : undefined;
}

export function buildSideView(input: SideInput): SideView {
  const { notice, noticeLevel, reminders, actions, gpu } = input;
  const answer = statusAnswer(input.snapshot);

  return { notice, noticeLevel, reminders, actions, gpu, figures: figuresOf(answer, input.snapshot, input.totals, input.server), cleanup: cleanupOf(input, answer) };
}
