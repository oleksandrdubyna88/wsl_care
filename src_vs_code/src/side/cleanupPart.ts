import type { StatusAnswer, VerbOutcome } from '../client/outcome';
import { failureText } from '../failureText';
import { age } from '../panel/format';
import { at } from '../panel/jsonPath';
import { amount, isJson, text } from '../panel/read';
import { eligibleRows } from '../panel/timerRows';
import type { CleanupControls } from '../panel/view';
import type { Snapshot } from '../state/outcomeStore';
import { capital, sizeText } from '../text/format';
import { ASKING } from './figures';
import type { SideCleanup, SideFigure, SideTotals } from './sideView';
import type { Known, PeriodTotals, Totals } from './totalsHost';

/** The cleanup of the side panel: its buttons and their one line, and what the past runs did. Pure. */

export interface CleanupInput {
  readonly server: boolean;
  /** The newest outcomes: a cleanup never starts from an old one. */
  readonly snapshot: Snapshot;
  /** The last `status`, also when the newest read failed. */
  readonly last: StatusAnswer | undefined;
  /** The newest read failed. */
  readonly failed: boolean;
  readonly controls: CleanupControls;
  readonly totals: Totals;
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

function row(id: string, label: string, value: string, full = value): SideFigure {
  return { id, label, value, full, level: 'none' };
}

/** What nobody knows: on its way, or not to be had. */
function unknownWord(part: 'notRead' | undefined, failed: boolean): string {
  return part === 'notRead' || failed ? 'not read' : ASKING;
}

function lastCheck({ totals, failed, wallNow }: CleanupInput): string {
  const check = totals.lastCheck;
  if (typeof check === 'object') {
    return `${since(check.startedAt, wallNow)}, ${startedBy(check.trigger)}${check.outcome === 'completed' ? '' : ` — ${check.outcome}`}`;
  }

  return check === 'none' ? 'none in the last 7 days' : unknownWord(check, failed);
}

function cleanupWords(cleanup: unknown, now: number): readonly [value: string, full?: string] {
  const when = since(text(cleanup, 'startedAt'), now);
  const freed = `freed ${sizeText(amount(cleanup, 'freedBytes'))}`;

  return at(cleanup, 'available') === false ? ['none yet'] : [`${when}: ${freed}`, `${when}, ${startedBy(text(cleanup, 'trigger'))}: ${freed}, ${text(cleanup, 'count')} objects`];
}

function lastCleanup({ last, failed, wallNow }: CleanupInput): SideFigure {
  const cleanup = last?.body.lastCleanup;

  return row('lastCleanup', 'Last cleanup', ...(isJson(cleanup) ? cleanupWords(cleanup, wallNow) : [unknownWord(last && 'notRead', failed)] as const));
}

function totalsRow(period: string, totals: Known<PeriodTotals>, failed: boolean): SideTotals {
  if (typeof totals === 'object') {
    return { period, runs: String(totals.runs), cleanups: String(totals.cleanups), freed: sizeText(totals.freedBytes) };
  }
  const word = unknownWord(totals, failed);

  return { period, runs: word, cleanups: word, freed: word };
}

/** "Cleaning… A7, started 2 min ago": what runs now, in the daemon's words. */
function runningLine({ controls, last, wallNow }: CleanupInput): string {
  const running = at(last?.body, 'running');
  const started = text(running, 'state') === 'live' ? text(running, 'startedAt', '') : '';

  return started === '' ? controls.state : `${controls.state}, started ${since(started, wallNow)}`;
}

/** What the one line has no room for: a run that needs the person, a daemon that is too old, a preview that failed. */
function notesOf({ controls, snapshot, failed }: CleanupInput): CleanupControls['results'] {
  const known: readonly (readonly [boolean, string, CleanupControls['stateLevel']])[] = [
    [controls.stateLevel !== 'none', controls.state, controls.stateLevel],
    [!failed && isHeld(controls) && snapshot.status !== undefined, controls.reason, 'none'],
    [true, controls.stopText, 'none'],
    [!failed, previewFailure(snapshot.preview), 'warn'],
  ];

  return known.filter(([shown, sentence]) => shown && sentence !== '').map(([, sentence, level]) => ({ sentence, level }));
}

function previewFailure(preview: VerbOutcome | undefined): string {
  return preview === undefined || preview.kind === 'answered' ? '' : `What can be cleaned was not read: ${failureText(preview).sentence}`;
}

type Words = readonly (readonly [so: boolean, words: string])[];

/** The words of the first line that is so. */
function firstOf(words: Words, otherwise: string): string {
  return words.find(([so]) => so)?.[1] ?? otherwise;
}

function nothingToClean({ preview, checking }: Snapshot, server: boolean): string {
  return firstOf([
    [checking || preview === undefined, `Asking ${server ? 'the server ' : ''}what can be cleaned…`],
    [preview?.kind !== 'answered', 'What can be cleaned was not read'],
  ], 'Docker has nothing to clean now');
}

/** Why nothing can start while nothing runs: the daemon is too old, or no action is there. The sentence is in the notes. */
function isHeld({ state, reason }: CleanupControls): boolean {
  return state === '' && reason !== '';
}

function isInFlight({ state, stateLevel }: CleanupControls): boolean {
  return state !== '' && stateLevel === 'none';
}

function lineOf(input: CleanupInput, cleanable: number): string {
  const { controls, snapshot, server, failed } = input;
  const nothing = nothingToClean(snapshot, server);

  return firstOf([
    [failed, `Cleaning needs an answer from the ${server ? 'server' : 'daemon'}`],
    [isInFlight(controls), runningLine(input)],
    [snapshot.status === undefined, nothing],
    [isHeld(controls), 'Cleaning is not available now'],
    [controls.reason !== '', capital(controls.reason)],
    [cleanable > 0, 'Ready to clean'],
  ], nothing);
}

export function cleanupOf(input: CleanupInput): SideCleanup {
  const { controls, totals, snapshot, server, failed } = input;
  // A server's preview takes up to a minute, and until it is there the figures can be from before a cleanup.
  const cleanRows = failed || (server && snapshot.checking) ? [] : eligibleRows(controls, snapshot);

  return {
    line: lineOf(input, cleanRows.length), check: controls.fullCheck, cleanRows, stop: controls.stop, notes: notesOf(input), results: controls.results,
    past: [row('lastCheck', 'Last check', lastCheck(input)), lastCleanup(input)],
    totals: [totalsRow('24 hours', totals.day, failed), totalsRow('7 days', totals.week, failed), totalsRow('30 days', totals.month, failed)],
  };
}
