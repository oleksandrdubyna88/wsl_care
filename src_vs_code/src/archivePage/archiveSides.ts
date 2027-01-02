import { lastRunText, lockText } from '../archive/archiveView';
import type { JsonObject } from '../client/outcome';
import type { RenderAnswer, RenderResult, WindowsReadOutcome } from '../client/windowsTasks';
import { WSL_NAME } from '../servers/machines';
import { safeText } from '../text/safeText';
import type { CopyState } from '../windowsTasks/tasksState';
import type { ArchivePageView, ArchiveSideId, ArchiveSideRow } from './archiveView';

/**
 * The two sides of the Archive page, and what only the Windows side says. Pure.
 *
 * Which exe answers what (issue #245):
 *
 * - `archive list` and `archive status` are asked of the BUNDLED exe. It is there without any installed task, it is the build that this
 *   extension's types are made for, and both exes read the same settings, state and index, which are no part of the exe's folder.
 * - Whether the Windows archive task only previews is the answer of the STAGED copy (`tasks render archive`), because that copy is what
 *   the task starts. The Windows tasks' host asks it (`windowsTasks/tasksHost.ts`); without a copy the page says so, and the list stays.
 */

interface SideText {
  readonly name: string;
  readonly line: string;
  /** `archive list` answered that no archive folder is set on this side: the normal start. */
  readonly noBase: string;
  readonly empty: string;
}

const KIND = 'this PC';

const SIDES: { readonly [S in ArchiveSideId]: SideText } = {
  wsl: {
    name: WSL_NAME, line: 'Sessions archived from this distribution',
    noBase: 'No archive folder is chosen for this distribution, so nothing is archived here.',
    empty: 'Nothing is archived here yet.',
  },
  windows: {
    name: 'Windows', line: 'Sessions archived from Windows',
    noBase: 'No archive folder is set for Windows, so nothing is archived here. It is the setting archive.baseFolder of the Windows program, see the help.',
    empty: 'Nothing is archived here yet. That is normal until the Windows archive task has moved a session.',
  },
};

const SIDE_IDS: readonly ArchiveSideId[] = ['wsl', 'windows'];

export function sideParts(shown: ArchiveSideId): Pick<ArchivePageView, 'sides' | 'side' | 'restorable'> {
  const { name, line } = SIDES[shown];

  return { sides: SIDE_IDS.map((id): ArchiveSideRow => ({ id, name: SIDES[id].name, kind: KIND, selected: id === shown })), side: { name, kind: KIND, line }, restorable: shown === 'wsl' };
}

export function noBaseNote(side: ArchiveSideId): string {
  return SIDES[side].noBase;
}

export function emptySideNote(side: ArchiveSideId): string {
  return SIDES[side].empty;
}

// ---- Windows ----

const REASON_MAX = 300;

/** What the host knows of the Windows side beside the list: each read has its own answer, and none hides another. */
export interface WindowsFacts {
  /** `archive status` — `undefined` while it is asked. */
  readonly status: WindowsReadOutcome | undefined;
  /** The staged copy, as the Windows tasks' host found it. */
  readonly copy: CopyState;
}

export function windowsFailure(outcome: Exclude<WindowsReadOutcome, { kind: 'read' }>): string {
  return outcome.kind === 'readRefused' ? outcome.detail : outcome.reason;
}

export function statusBodyOf({ status }: WindowsFacts): JsonObject | undefined {
  return status?.kind === 'read' ? status.body : undefined;
}

/** The lock and the last run of the Windows archive — or why they are not known. */
export function statusNotes({ status }: WindowsFacts): readonly string[] {
  if (status === undefined) {
    return ['Reading the state of the Windows archive…'];
  }

  return status.kind === 'read'
    ? [lockText(status.body), lastRunText(status.body) || 'There is no record of an archive run on Windows yet.']
    : [`The state of the Windows archive could not be read: ${safeText(windowsFailure(status), REASON_MAX)}`];
}

function modeUnknown(reason: string): string {
  return `It is not known whether the Windows archive task only previews: ${safeText(reason, REASON_MAX)}`;
}

function dryNote({ dry }: RenderAnswer, listed: boolean): string {
  if (!dry.dryRun) {
    return '';
  }

  return `Dry run: the Windows archive task only previews, and nothing was moved by it in this mode (${safeText(dry.reason, REASON_MAX)}).${listed ? ' The sessions below were archived outside the dry run.' : ''}`;
}

type Answered = Extract<RenderResult, { readonly answer: RenderAnswer }>;

function renderNote(render: RenderResult | undefined, listed: boolean): string {
  if (render === undefined) {
    return modeUnknown('the staged copy was not asked');
  }

  return 'answer' in render ? dryNote((render as Answered).answer, listed) : noAnswerNote(render);
}

/** A configuration in error moves nothing: the daemon then only previews (`ArchiveBody.Decide`). */
function noAnswerNote(render: Exclude<RenderResult, Answered>): string {
  return render.kind === 'configurationInError'
    ? `The configuration of the Windows program is in error, so the Windows archive task only previews and moves nothing: ${safeText(render.reason, REASON_MAX)}`
    : modeUnknown(render.reason);
}

const NOT_STAGED = 'There is no staged copy of this version of the Windows program, so it is not known whether the Windows archive task only previews. "Install the Windows archive task" on the page Logs makes the copy. The list does not need it.';

const COPY_NOTES: { readonly [K in CopyState['kind']]: (copy: Extract<CopyState, { kind: K }>, listed: boolean) => string } = {
  // No exe can be started here at all: the list says why.
  unavailable: () => '',
  checking: () => 'Asking whether the Windows archive task only previews…',
  digestUnreadable: (copy) => modeUnknown(copy.reason),
  notStaged: () => NOT_STAGED,
  unreadable: (copy) => modeUnknown(copy.reason),
  staged: (copy, listed) => renderNote(copy.renders.archive, listed),
};

/** The daemon drops the settings of a file it cannot read: a folder that is missing in its answers is then no choice of the person. */
export function configurationBroken(copy: CopyState): boolean {
  return copy.kind === 'staged' && copy.renders.archive?.kind === 'configurationInError';
}

/** There is no *Restore* for this side, and a list that looks like the other one says why. */
export const RESTORE_ELSEWHERE = 'This page only shows the sessions of Windows. To restore one, use a terminal: the help says how.';

/** Whether the Windows archive task moves anything now — '' when it does. `listed`: the list holds sessions. */
export function taskNote(copy: CopyState, listed: boolean): string {
  return (COPY_NOTES[copy.kind] as (c: CopyState, l: boolean) => string)(copy, listed);
}
