import { TASK_NAMES, type TaskName } from '../client/verbs';
import type { RenderAnswer } from '../client/windowsTasks';
import { programLine, type Engine } from '../powershell/engineTypes';
import { TASK_FOLDER } from '../scheduler/taskFolder';
import { noticeText } from '../text/safeText';

/**
 * The modals of the Windows tasks watch and archive, and of the removal of all (the cleanup's own are in `cleanupPrompts.ts`) (WR-E3 of PLAN_windows_runner.md §3.4, §3.8): what ONE unelevated PowerShell will do, said before
 * it does it. Every value the daemon supplied passes `noticeText` (control characters, bidi overrides and markdown links become
 * harmless text). The install's modal sits beside a read-only tab holding the exact script — the XML the daemon rendered inside it.
 *
 * Words this module may not spell, because the shipped bundle is scanned for them: the daemon's settings verb as an argv word (the
 * exact command that turns the dry run off is the README's, not a literal of the bundle), and the plain word for the staging folder's
 * parent. A literal that names a verb of the daemon is the verb module's alone.
 */

/** What the person is asked: the question, what runs, and the label of the one button that says yes. */
export interface TasksPrompt {
  readonly message: string;
  readonly detail: string;
  readonly confirm: string;
}

const INSTALL_CONFIRM = 'Install it (one PowerShell, not elevated)';
const REMOVE_CONFIRM = 'Remove them (one PowerShell, not elevated)';
export const RUN_CONFIRM = 'Start it now (one PowerShell, not elevated)';

/** The numbers the daemon's render reports, by key — what the task's triggers and deadlines are. A missing key is said so, never guessed. */
const NOT_REPORTED = '(not reported)';

function numberText(answer: RenderAnswer, key: string): string {
  const found = answer.numbers.find((n) => n.key === key);

  return found === undefined ? NOT_REPORTED : String(found.value);
}

/** The render's numbers of each task: its delay after the logon, its interval, and the limit of its supervisor. */
const TIMES: { readonly [K in TaskName]: { readonly delay: string; readonly delayUnit: string; readonly every: string; readonly everyUnit: string; readonly limit: string } } = {
  watch: { delay: 'windowsTasks.watchLogonDelaySeconds', delayUnit: 's', every: 'mcpWatchdog.periodMinutes', everyUnit: 'min', limit: 'mcpWatchdog.runLimitMinutes' },
  archive: { delay: 'windowsTasks.archiveLogonDelayMinutes', delayUnit: 'min', every: 'windowsTasks.archiveEveryHours', everyUnit: 'h', limit: 'timer.runLimitMinutes' },
  cleanup: { delay: 'windowsTasks.cleanupLogonDelayMinutes', delayUnit: 'min', every: 'windowsTasks.cleanupEveryHours', everyUnit: 'h', limit: 'timer.runLimitMinutes' },
};

/** What each task does: for the outcome's sentence, for the install's question, and while its dry run is on. */
const WORDS: { readonly [K in TaskName]: { readonly what: string; readonly body: string; readonly dry: string; readonly changes: string } } = {
  watch: {
    what: 'the Windows MCP watch', dry: 'samples only', changes: '',
    body: 'Each run samples the Windows MCP servers into the daemon\'s CPU ledger and acts on nothing (the stop of idle servers arrives in a later version).',
  },
  archive: {
    what: 'the archive of the Windows side\'s aged AI sessions', dry: 'previews only', changes: 'the archive task may move session files when the dry line says it acts.',
    body: 'Each run archives the Windows side\'s aged AI sessions (archive run); while dry it previews what it would move (archive preview).',
  },
  cleanup: {
    what: 'the cleanup of your Windows temp folder', dry: 'counts only', changes: 'the cleanup may delete old entries of the temp folder when its page says so.',
    body: 'Each run deletes old entries of your Windows temp folder; while dry it only counts them.',
  },
};

/** The triggers, in words, from the render's numbers: the task's first run after logon and how it repeats. */
function triggersLine(task: TaskName, answer: RenderAnswer): string {
  const { delay, delayUnit, every, everyUnit } = TIMES[task];

  return `The task starts at logon + ${numberText(answer, delay)} ${delayUnit}, then every ${numberText(answer, every)} ${everyUnit}.`;
}

/** What a task does, for the outcome's sentence ("Task Scheduler runs <what> every <cadence>"). */
export function whatOf(task: TaskName): string {
  return WORDS[task].what;
}

/** How often a task runs, from the render's numbers: a number the render did not report is said so. */
export function cadenceOf(task: TaskName, answer: RenderAnswer): string {
  return `${numberText(answer, TIMES[task].every)} ${TIMES[task].everyUnit}`;
}

function deadlineLine(task: TaskName, answer: RenderAnswer): string {
  return `Each run is ended by its own supervisor after ${numberText(answer, TIMES[task].limit)} min (its whole process tree), and by Task Scheduler after ${answer.executionTimeLimitMinutes} min.`;
}

function dryLines(answer: RenderAnswer): string[] {
  const reason = `Dry run: ${noticeText(answer.dry.reason)}`;
  if (!answer.dry.dryRun) {
    return [reason];
  }

  return [reason, `While dry the task ${WORDS[answer.task].dry} and changes nothing; the dry run ends when the daemon's dryRun setting is turned off on the Windows side — this extension never writes the daemon's settings.`];
}

const LIMITATIONS = [
  'The task runs only while you are logged on (an interactive-token task does not run logged out).',
  'If UAC is off (EnableLUA=0) or this is the built-in Administrator account, every process counts as elevated and the task\'s runs are refused with exit 81 — the panel shows it.',
];

/**
 * The install's modal: the ONE PowerShell that runs as you and registers `\wsl-care\<task>`, what the task is and does, the copy it
 * starts (already staged — the plan's order stages before it asks), the engine, the limits, and how to undo it.
 */
export function installPrompt(task: TaskName, answer: RenderAnswer, engine: Engine): TasksPrompt {
  return {
    message: `Install the Windows ${task} task — a scheduled task that runs as you, not elevated?`,
    detail: [
      `One PowerShell runs AS YOU — not elevated, no UAC prompt — and registers ONE scheduled task, \\${TASK_FOLDER}\\${task}, exactly as the read-only editor tab beside this dialog shows (create or replace, so install is also update).`,
      programLine(engine),
      '',
      noticeText(`It runs as your account (${answer.userSid}), interactive token, least privilege — never elevated, never as SYSTEM.`),
      triggersLine(task, answer),
      deadlineLine(task, answer),
      noticeText(`It starts the verified copy ${answer.command} (SHA-256 ${answer.digest}, release ${answer.version}) — a copy of this extension's bundled daemon, never the extension folder. GitHub's attestation proves the released bytes; the copy adds no integrity against your own account.`),
      'The copy is already staged; *Remove the Windows tasks* deletes it.',
      ...dryLines(answer),
      WORDS[task].body,
      '',
      ...LIMITATIONS,
      'Remove the tasks and the copy at any time with *Remove the Windows tasks*. Nothing else on Windows is changed.',
    ].map(noticeText).join('\n'),
    confirm: INSTALL_CONFIRM,
  };
}

/** The removal's modal: the exact script it runs, then the daemon's removal of the staged copies — and the rule for a copy still executing. */
export function removePrompt(script: string, engine: Engine): TasksPrompt {
  return {
    message: 'Remove the Windows tasks and their staged copy?',
    detail: [
      `One PowerShell runs AS YOU — not elevated — and runs exactly this: it deletes the tasks ${TASK_NAMES.map((name) => `\\${TASK_FOLDER}\\${name}`).join(', ')} when present, and the folder only when nothing else is in it (the Windows Time guard's task keeps it).`,
      `Then the daemon's staged-copy removal deletes every staged copy under your LocalAppData's ${TASK_FOLDER}\\bin — a copy whose exe is still executing (a task run in progress) is kept and named, and the next install or removal retries it.`,
      programLine(engine),
      '',
      script,
      '',
      'A task run in progress is not waited for; Task Scheduler may stop it. Nothing else on Windows is changed.',
    ].map((line) => (line === script ? line : noticeText(line))).join('\n'),
    confirm: REMOVE_CONFIRM,
  };
}

/** What a start now changes, said precisely: no settings and no other task; the archive task may MOVE session files once its dry line says it acts. */
function runChanges(task: TaskName): string {
  const { changes } = WORDS[task];

  return `No Windows settings or other tasks are changed${changes === '' ? '.' : `; ${changes}`}`;
}

/**
 * The run-now modal (WR-E4): ONE PowerShell as you asks Task Scheduler to start the task the way its next trigger would, and — since the archive task MOVES
 * files once the dry run is off — the exact script is in the detail, verbatim (the removal's shape; it is short, no read-only tab). Every line but the
 * script passes `noticeText`.
 */
export function runPrompt(task: TaskName, script: string, engine: Engine): TasksPrompt {
  return {
    message: `Start the Windows ${task} task now — as you, not elevated?`,
    detail: [
      `One PowerShell runs AS YOU — not elevated, no UAC prompt — and asks Task Scheduler to start \\${TASK_FOLDER}\\${task} exactly as its next trigger would: the registered copy, your account, an interactive token, the least privilege.`,
      `What it does: ${whatOf(task)}.`,
      'If the task is already running nothing new is started, and the panel says so.',
      programLine(engine),
      '',
      script,
      '',
      "The panel's dry line says whether the run previews or acts. " + runChanges(task),
    ].map((line) => (line === script ? line : noticeText(line))).join('\n'),
    confirm: RUN_CONFIRM,
  };
}
