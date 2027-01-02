import type { TempGroup, TempPreview } from '../client/tempPreview';
import type { RenderAnswer } from '../client/windowsTasks';
import { programLine, type Engine } from '../powershell/engineTypes';
import { sizeText } from '../text/format';
import { noticeText } from '../text/safeText';
import { countingDays, ruleText, type CleanupDoes, type CleanupSettings } from './cleanupState';
import type { TasksPrompt } from './tasksPrompts';

/**
 * The questions before the cleanup of the Windows temp folder is installed, started or removed. Each says what happens in the words of the page
 * (`windowsCleaningPage/`), with the numbers of the answers that were read for it just before. Text of the Windows program passes `noticeText`.
 */

const RUN_LABEL = 'Run the task now…';

const LIMITS = 'It runs as you, without administrator rights. It refuses to work when VS Code was started as an administrator, when UAC is off, or with the built-in account Administrator. Then start VS Code normally, switch UAC on, or use a normal account.';

function count(n: number): string {
  return n.toLocaleString('en-US');
}

/** `1 entry`, `1,200 entries`. */
export function entries(n: number): string {
  return `${count(n)} ${n === 1 ? 'entry' : 'entries'}`;
}

/** The size of files, which is not the free space that a person wins. */
export function logicalSize(bytes: number): string {
  return `${sizeText(bytes)} (logical size)`;
}

function numberOf(answer: RenderAnswer, key: string): string {
  return String(answer.numbers.find((n) => n.key === key)?.value ?? '(not reported)');
}

function scheduleLine(answer: RenderAnswer): string {
  const [delay, hours, limit] = ['windowsTasks.cleanupLogonDelayMinutes', 'windowsTasks.cleanupEveryHours', 'timer.runLimitMinutes'].map((key) => numberOf(answer, key));

  return `It starts ${delay} minutes after you log on to Windows, then every ${hours} hours. A run is stopped after ${limit} minutes.`;
}

/** What ends the counting for good: with the setting `dryRun` on, the days alone do not. */
function afterwards(setting: boolean): string {
  return setting ? 'After them it deletes only when you also switch off the setting dryRun of the Windows program. The page shows the command.' : 'After them it deletes.';
}

function countsAtFirst(does: Extract<CleanupDoes, { kind: 'counts' }>, now: number): string {
  const left = countingDays(does, now);
  if (left === undefined) {
    return 'It only counts and deletes nothing while the setting dryRun of the Windows program is on. Its first days are over: an installation does not start them again. The page shows the command that switches dryRun off.';
  }

  return 'until' in left
    ? `It only counts until ${left.until}, and deletes nothing. These days began with the first run of an earlier task: an installation does not start them again. ${afterwards(does.dry.setting)}`
    : `At first it only counts and deletes nothing. The ${left.fromFirstRun} days of counting begin with the first run. ${afterwards(does.dry.setting)}`;
}

const WILL: { readonly [K in Exclude<CleanupDoes['kind'], 'counts'>]: string } = {
  deletes: 'It deletes from its first run on: its first days of counting are over, and the setting dryRun of the Windows program is off.',
  switchedOff: 'It does nothing while the switch auto.A23 of the Windows program is off.',
  broken: 'It does nothing until the settings file of the Windows program is corrected.',
  notKnown: 'It is not known if a run deletes now.',
};

export function installCleanupPrompt({ answer, settings, does, again }: { readonly answer: RenderAnswer; readonly settings: CleanupSettings; readonly does: CleanupDoes; readonly again: boolean }, engine: Engine, now: number): TasksPrompt {
  return {
    message: again ? 'Install the daily cleanup of your Windows temp folder again?' : 'Install the daily cleanup of your Windows temp folder?',
    detail: [
      `It deletes old files and folders that stand directly in your Windows temp folder. ${ruleText(settings)} The folder claude is never touched.`,
      scheduleLine(answer),
      does.kind === 'counts' ? countsAtFirst(does, now) : WILL[does.kind],
      `After this installation it starts after your next logon. To start it today, press “${RUN_LABEL}” then.`,
      LIMITS,
      'You can remove it at any time with “Remove the task…”.',
      `One PowerShell does this, once. Its script is open in the editor. ${programLine(engine)}`,
    ].map(noticeText).join('\n\n'),
    confirm: 'Install it (one PowerShell, not elevated)',
  };
}

// ---- run ----

/** What the yes stands for: a run that only counts, or one that deletes what this look found. */
export type RunPromise = { readonly kind: 'counts'; readonly does: Extract<CleanupDoes, { kind: 'counts' }> } | { readonly kind: 'deletes'; readonly preview: TempPreview };

const PATHS_IN_QUESTION = 3;
const GROUPS_IN_QUESTION = 15;

function groupLines({ pattern, count: size, bytes, paths }: TempGroup): string[] {
  const named = paths.slice(0, PATHS_IN_QUESTION);
  const rest = size - named.length;

  return [`${pattern}: ${entries(size)}, ${sizeText(bytes)}`, ...named.map((path) => `    ${path}`), ...(rest > 0 ? [`    and ${count(rest)} more`] : [])];
}

/** The same list as on the page: every group with its count and size, the first paths of each, and the groups that no answer names. */
function listLines({ groups, notShown, counts, bytes }: TempPreview): string[] {
  const can = groups.filter((group) => group.verdict === 'eligible');
  const hidden = can.length - Math.min(can.length, GROUPS_IN_QUESTION) + notShown.eligible;

  return [`Can go now: ${entries(counts.eligible)}, ${logicalSize(bytes)}.`, '', ...can.slice(0, GROUPS_IN_QUESTION).flatMap(groupLines), ...(hidden > 0 ? [`and ${count(hidden)} more groups of names, see the page`] : [])];
}

function deletesLines(preview: TempPreview): string[] {
  return [
    'It deletes now. What is deleted can not be brought back.',
    ...listLines(preview), '',
    'This is the look of a moment ago, and the page shows it too. The program looks again when it starts, with the same list of names and the same age. So the real list can differ a little: an entry that changed stays, and one that became old enough goes too.',
    ...(preview.counts.deferred > 0 ? ['There are more old entries than one run takes. The next runs go on.'] : []),
  ];
}

function countsLines(does: Extract<CleanupDoes, { kind: 'counts' }>, now: number): string[] {
  const left = countingDays(does, now);

  return ['It only counts now and deletes nothing.', ...(left !== undefined && 'fromFirstRun' in left ? [`The first ${left.fromFirstRun} days of counting begin with this run.`] : []), 'The program checks its settings again when it starts.'];
}

export function runCleanupPrompt(promise: RunPromise, engine: Engine, now: number): TasksPrompt {
  return {
    message: promise.kind === 'deletes' ? 'Delete these old entries of your Windows temp folder now?' : 'Run the cleanup of your Windows temp folder now?',
    detail: [
      ...(promise.kind === 'deletes' ? deletesLines(promise.preview) : countsLines(promise.does, now)),
      '',
      `Task Scheduler starts your own task, as you, without administrator rights. If it already works, nothing new is started. ${programLine(engine)}`,
    ].map(noticeText).join('\n'),
    confirm: promise.kind === 'deletes' ? 'Delete now (one PowerShell, not elevated)' : 'Start it now (one PowerShell, not elevated)',
  };
}

// ---- remove ----

export function removeCleanupPrompt(engine: Engine): TasksPrompt {
  return {
    message: 'Remove the daily cleanup of your Windows temp folder?',
    detail: [
      'The task is removed. Files are not touched. The other Windows tasks stay.',
      'The copy of the program (about 20 MB) stays, because the other tasks may use it. “Remove the Windows tasks” in Logs, Now, Health removes it too.',
      `One PowerShell does this, once. ${programLine(engine)}`,
    ].map(noticeText).join('\n\n'),
    confirm: 'Remove it (one PowerShell, not elevated)',
  };
}
