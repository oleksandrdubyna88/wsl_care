import type { DryState } from '../client/windowsTasks';
import type { LastRun } from '../scheduler/schedulerAnswer';
import { safeText } from '../text/safeText';
import { localTimeOf } from '../text/format';
import type { CleanupRecordRead } from '../windowsTasks/cleanupRecord';
import type { LookState } from '../windowsTasks/cleanupReads';
import { cleanupDoes, countingDays, ruleText, type CleanupDoes, type CleanupSettings } from '../windowsTasks/cleanupState';
import type { CopyState, TaskRow } from '../windowsTasks/tasksState';
import type { CleaningButton, CleaningLine, CleaningView } from './cleaningView';
import { lastRunLine } from './lastRunText';
import { lookLines, lookLists, previewOf, staysText } from './lookText';

/** The page "Cleaning on Windows" from what was read. Pure. Nothing here is a memory of the page: each line comes from an answer. */

export interface CleaningFacts {
  readonly row: TaskRow;
  /** Nothing when the task is not registered or was not read. */
  readonly lastRun: LastRun | undefined;
  readonly record: CleanupRecordRead | undefined;
  readonly copy: CopyState;
  readonly settings: CleanupSettings | string | undefined;
  readonly look: LookState;
  /** A PowerShell of the extension works on the Windows tasks, in any window. */
  readonly held: boolean;
  /** The bundled Windows program, for the commands that the person may copy. */
  readonly program: string | undefined;
  readonly now: number;
}

const REASON_MAX = 300;
/** `preview.maxItems` by default, while the settings are not known. */
const LISTED = 20;

const WHAT = 'Deletes old files and folders that known tools left directly in your Windows temp folder, once a day. The folder claude always stays.';

const plain = (text: string): CleaningLine => ({ text, level: 'none' });
const warn = (text: string): CleaningLine => ({ text, level: 'warn' });

function ruleLine(settings: CleaningFacts['settings']): CleaningLine {
  if (settings === undefined) {
    return plain('Reading the settings of the Windows program…');
  }

  return typeof settings === 'string'
    ? warn(`The list of names and the age are not known: the settings of the Windows program could not be read. ${safeText(settings, REASON_MAX)}`)
    : plain(`${ruleText(settings)} These values are from the settings of the Windows program.`);
}

// ---- the task ----

const INSTALLED: CleaningLine = { text: 'The daily task is installed.', level: 'ok' };
const OTHER = 'The daily task is not as this version of the extension installs it. Install it again to update it.';

const ROWS: { readonly [K in TaskRow['kind']]: (row: Extract<TaskRow, { kind: K }>, facts: CleaningFacts) => CleaningLine[] } = {
  checking: () => [plain('Asking Task Scheduler…')],
  unknown: ({ reason }) => [warn(`The state of the daily task is not known: ${safeText(reason, REASON_MAX)}. Press Read again.`)],
  unreadable: ({ reason }) => [warn(`The daily task is there, but Task Scheduler could not read it: ${safeText(reason, REASON_MAX)}. Press Read again.`)],
  notInstalled: () => [plain('The daily task is not installed. Nothing is deleted.')],
  disabled: () => [warn('The daily task is switched off in Task Scheduler. Install it again to switch it on.')],
  running: (_row, { lastRun, now }) => [INSTALLED, plain(`It works now${lastRun?.kind === 'ran' ? `, since ${localTimeOf(lastRun.utc, now, 'today ')}` : ''}. You can close this page.`)],
  updateNeeded: ({ why, detail }) => [warn(why === 'cannotCompare' ? `${OTHER} (${safeText(detail, REASON_MAX)})` : OTHER)],
  installed: () => [INSTALLED],
};

function taskLines(facts: CleaningFacts): CleaningLine[] {
  const lines = (ROWS[facts.row.kind] as (row: TaskRow, all: CleaningFacts) => CleaningLine[])(facts.row, facts);

  return facts.held ? [...lines, plain('Another step with the Windows tasks is open. The buttons wait for its end.')] : lines;
}

// ---- what a run does now ----

const DRY_SETTING = 'Windows has a setting dryRun of its own. It is on, so nothing is deleted after these days either. The switch “The timer” of the page Settings is only for WSL.';
const DRY_ONLY = 'The first days of counting are over. Nothing is deleted only because the setting dryRun of the Windows program is on. The switch “The timer” of the page Settings is only for WSL.';

function countsLines(does: Extract<CleanupDoes, { kind: 'counts' }>, now: number): CleaningLine[] {
  const left = countingDays(does, now);
  if (left === undefined) {
    return [plain('A run only counts now, it deletes nothing.'), plain(DRY_ONLY)];
  }
  const head = 'until' in left ? `A run only counts until ${left.until}, it deletes nothing.` : `A run only counts now, it deletes nothing. The ${left.fromFirstRun} days of counting begin with the first run.`;

  return [plain(head), ...(does.dry.setting ? [plain(DRY_SETTING)] : [])];
}

const DOES: { readonly [K in CleanupDoes['kind']]: (does: Extract<CleanupDoes, { kind: K }>, now: number) => CleaningLine[] } = {
  notKnown: () => [warn('It is not known if a run deletes now. Press Read again.')],
  broken: () => [],
  switchedOff: () => [warn('A run does nothing now: the switch auto.A23 of the Windows program is off.')],
  counts: countsLines,
  deletes: () => [plain('A run deletes now.')],
};

const BROKEN = 'The settings file of the Windows program has an error. Until it is corrected nothing is deleted, and the task can not be installed or started from here. The Help says how.';

/** The rows of a task that this version installed: only there the staged copy speaks for it. */
const OURS: ReadonlySet<TaskRow['kind']> = new Set(['installed', 'running']);

function isBroken({ settings }: CleaningFacts): boolean {
  return typeof settings === 'object' && settings.broken;
}

function dryOf(copy: CopyState): DryState | undefined {
  const render = copy.kind === 'staged' ? copy.renders.cleanup : undefined;

  return render?.kind === 'registrable' ? render.answer.dry : undefined;
}

/** What a run of the installed task does; nothing while a part of the answer is still read. */
function doesOf({ row, copy, settings }: CleaningFacts): CleanupDoes | undefined {
  return !OURS.has(row.kind) || settings === undefined || copy.kind === 'checking' ? undefined : cleanupDoes(settings, dryOf(copy));
}

function doesLines(facts: CleaningFacts, does: CleanupDoes | undefined): CleaningLine[] {
  const lines = does === undefined ? [] : (DOES[does.kind] as (d: CleanupDoes, now: number) => CleaningLine[])(does, facts.now);

  return isBroken(facts) ? [warn(BROKEN)] : lines;
}

/** The setting that ends this state. */
function changeOf(does: CleanupDoes): { readonly why: string; readonly to: string } | undefined {
  if (does.kind === 'switchedOff') {
    return { why: 'This command switches it on. Type it in a PowerShell that is not an administrator, then press Read again:', to: 'auto.A23 true' };
  }

  return does.kind === 'counts' && does.dry.setting
    ? { why: 'This command switches dryRun off, also for the Windows archive task. Nothing is deleted before the days of counting are over. Type it in a PowerShell that is not an administrator, then press Read again:', to: 'dryRun false' }
    : undefined;
}

/** The command that ends the state, for the person to copy. This extension never writes the settings of the Windows program. */
function commandOf(does: CleanupDoes | undefined, program: string | undefined): CleaningView['command'] {
  const change = does === undefined ? undefined : changeOf(does);

  return program === undefined || change === undefined ? undefined : { why: change.why, text: `& '${program.replaceAll("'", "''")}' config set ${change.to}` };
}

// ---- the last run and the buttons ----

function lastLines({ row, lastRun, record, settings, now }: CleaningFacts): CleaningLine[] {
  const cut = typeof settings === 'object' ? settings.listed : LISTED;

  return lastRun === undefined || row.kind === 'running' ? [] : [lastRunLine(lastRun, record, { cut, now })];
}

type Offer = 'install' | 'again' | 'run' | 'remove';

const OFFERS: { readonly [K in TaskRow['kind']]: readonly Offer[] } = {
  checking: [], unknown: [], unreadable: ['again', 'remove'], notInstalled: ['install'], disabled: ['again', 'remove'],
  running: ['run', 'remove'], updateNeeded: ['again', 'remove'], installed: ['run', 'remove'],
};

/** The buttons that start a flow. The help names each. */
export const CLEANING_BUTTONS: { readonly [K in Offer]: Pick<CleaningButton, 'id' | 'label'> } = {
  install: { id: 'install', label: 'Install the daily task…' }, again: { id: 'install', label: 'Install again…' },
  run: { id: 'run', label: 'Run the task now…' }, remove: { id: 'remove', label: 'Remove the task…' },
};

function buttonsOf(facts: CleaningFacts): CleaningButton[] {
  const free = !facts.held && facts.row.kind !== 'running';
  const offers = OFFERS[facts.row.kind].filter((offer) => offer === 'remove' || !isBroken(facts));

  return [{ id: 'look', label: 'Look first', enabled: facts.look.kind !== 'looking' }, ...offers.map((offer) => ({ ...CLEANING_BUTTONS[offer], enabled: free }))];
}

export function buildCleaningView(facts: CleaningFacts): CleaningView {
  const does = isBroken(facts) ? undefined : doesOf(facts);
  const preview = previewOf(facts.look);

  return {
    what: WHAT, rule: ruleLine(facts.settings),
    lines: [...taskLines(facts), ...doesLines(facts, does), ...lastLines(facts), ...lookLines(facts.look, facts.now)],
    command: commandOf(does, facts.program), buttons: buttonsOf(facts),
    folder: preview === undefined ? '' : safeText(preview.folder, REASON_MAX), lists: lookLists(preview), stays: staysText(preview),
  };
}
