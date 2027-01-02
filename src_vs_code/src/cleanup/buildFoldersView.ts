import type { ViewLevel } from '../panel/view';
import type { RunningBlock } from '../root/rootOutcome';
import { gb, localTimeOf } from '../text/format';
import type { LookEnd, LookState } from './lookAndClean';
import { BUILD_FOLDERS, projects } from './buildPreview';
import type { JournalEntry } from './journal';
import type { NoticeLevel } from './resultText';
import { isQueuedOrLive } from './runMatching';

/** What the Settings page shows about the old build folders of one machine, below their age: the button, or why there is none. Pure. */

export interface BuildFoldersView {
  /** The distribution, or the alias of the server, whose folders these are. */
  readonly distro: string;
  readonly title: string;
  readonly lines: readonly string[];
  readonly level: ViewLevel;
  readonly button: { readonly label: string; readonly enabled: boolean } | undefined;
  /** A look or a cleaning uses the age now, so it must not change. */
  readonly holdsAge: boolean;
}

/** The last run that cleaned old build folders here. */
export interface LastClean {
  readonly at: string;
  readonly bytes: number;
  readonly projects: number;
}

export interface BuildFoldersFacts {
  readonly distro: string;
  readonly server: string | undefined;
  readonly look: LookState;
  readonly running: RunningBlock | undefined;
  /** The cleanups that are followed on this machine. */
  readonly entries: readonly JournalEntry[];
  /** Why no cleanup can start now, or `''`. */
  readonly blocked: string;
  readonly last: LastClean | undefined;
  readonly now: number;
}

const START = 'Look and clean now…';
const AGAIN = 'Look again';
const AGE = 'This button uses the age above. The size above is only for the timer.';
const STEPS = {
  looking: 'Looking through your projects… This can take several minutes.',
  asking: 'The list is ready. Answer the question to go on.',
  starting: 'Starting…',
} as const;

const LEVELS: Readonly<Record<NoticeLevel, ViewLevel>> = { info: 'none', warn: 'warn', error: 'critical' };

export function isBuildRun(actions: readonly string[]): boolean {
  return actions.length === 1 && actions[0] === BUILD_FOLDERS;
}

function lastLine(last: LastClean | undefined, now: number): readonly string[] {
  return last === undefined ? [] : [`Last time: ${gb(last.bytes)} freed from ${projects(last.projects)}, ${localTimeOf(last.at, now, 'today ')}.`];
}

function blockedLine(blocked: string): readonly string[] {
  return blocked === '' ? [] : [`Not possible now: ${blocked.replace(/\.$/, '')}.`];
}

type Shown = Omit<BuildFoldersView, 'title' | 'distro'>;

function daemonCleans(running: RunningBlock | undefined): boolean {
  return running !== undefined && isQueuedOrLive(running) && isBuildRun(running.actions);
}

/** Since when it cleans, or `undefined` while it does not. `''`: the daemon says so, and no entry here knows when it began. */
function cleaningSince({ running, entries }: BuildFoldersFacts): string | undefined {
  return [...entries.filter((entry) => isBuildRun(entry.actions)).map((entry) => entry.since), ...(daemonCleans(running) ? [''] : [])][0];
}

function cleaning(since: string, { now, server }: BuildFoldersFacts): Shown {
  const where = server === undefined ? 'this WSL' : 'this server';
  const from = since === '' ? '' : ` since ${localTimeOf(since, now, '')}`;

  return { lines: [`Cleaning on ${where}${from}. It can take half an hour or longer. You can close this window.`], level: 'none', button: undefined, holdsAge: true };
}

function working(step: keyof typeof STEPS): Shown {
  return { lines: [STEPS[step]], level: 'none', button: { label: START, enabled: false }, holdsAge: true };
}

function ended(end: LookEnd, { blocked }: BuildFoldersFacts): Shown {
  const button = end.again ? { label: AGAIN, enabled: blocked === '' } : undefined;

  return { lines: [...end.lines, ...(end.again ? blockedLine(blocked) : [])], level: LEVELS[end.level], button, holdsAge: false };
}

function idle({ blocked, last, now }: BuildFoldersFacts): Shown {
  return { lines: [AGE, ...blockedLine(blocked), ...lastLine(last, now)], level: 'none', button: { label: START, enabled: blocked === '' }, holdsAge: false };
}

function resting(look: LookState, facts: BuildFoldersFacts): Shown {
  const since = cleaningSince(facts);
  if (since !== undefined) {
    return cleaning(since, facts);
  }

  return look.kind === 'ended' ? ended(look, facts) : idle(facts);
}

/** A look on another distribution of this WSL is not this one's; it only blocks the button. */
function lookHere({ look, distro }: BuildFoldersFacts): LookState {
  return look.kind !== 'idle' && look.distro !== distro ? { kind: 'idle' } : look;
}

export function buildFoldersView(facts: BuildFoldersFacts): BuildFoldersView {
  const look = lookHere(facts);
  const title = facts.server === undefined ? 'Old build folders' : `Old build folders on the server ${facts.server}`;

  return { distro: facts.distro, title, ...(look.kind === 'idle' || look.kind === 'ended' ? resting(look, facts) : working(look.kind)) };
}
