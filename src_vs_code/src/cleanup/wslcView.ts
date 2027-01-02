import type { ViewLevel } from '../panel/view';
import type { RunningBlock } from '../root/rootOutcome';
import { localTimeOf } from '../text/format';
import type { JournalEntry } from './journal';
import type { LookEnd, LookState, LookStep } from './lookAndClean';
import type { NoticeLevel } from './resultText';
import { isQueuedOrLive } from './runMatching';
import type { AllState } from './wslcAll';
import { PART_TITLES, WSLC_IDS, type WslcId } from './wslcParts';

/** What the Settings page shows below the settings of each cleanup of WSL containers, and below all three. Pure. */

export type WslcButtonId = WslcId | 'all';

export interface WslcBlock {
  readonly id: WslcButtonId;
  readonly title: string;
  readonly lines: readonly string[];
  readonly level: ViewLevel;
  /** `stops`: it stops *all three* after the part that runs. */
  readonly button: { readonly label: string; readonly enabled: boolean; readonly stops: boolean } | undefined;
  /** A look or a cleaning uses the settings of this block now, so they must not change. */
  readonly holds: boolean;
}

export interface WslcView {
  readonly distro: string;
  readonly blocks: readonly WslcBlock[];
}

/** The end of the last run, in words. */
export interface LastPart {
  readonly at: string;
  readonly words: string;
}

export interface WslcFacts {
  readonly distro: string;
  readonly looks: { readonly [K in WslcId]: LookState };
  readonly all: AllState;
  readonly running: RunningBlock | undefined;
  /** The cleanups that are followed on this machine. */
  readonly entries: readonly JournalEntry[];
  /** Why no cleanup can start now, or `''`. */
  readonly blocked: string;
  readonly lasts: { readonly [K in WslcButtonId]?: LastPart };
  readonly now: number;
}

type Shown = Omit<WslcBlock, 'id' | 'title'>;

const START = 'Look and clean now…';
const START_ALL = 'Look and clean all three…';
const AGAIN = 'Look again';
const STOP = 'Stop after this part';

const IDLE_LINES: { readonly [K in WslcButtonId]: string } = {
  A25: 'The button shows what can go, and removes it after your yes. It uses the days above.',
  A26: 'The button shows a list, and you tick what may go. It uses the days and the switch above.',
  A27: 'The button shows a list, and you tick what may go. It uses the settings above.',
  all: 'One list of stopped containers, images and files, and one question. What is known to be unused is ticked there.',
};

const LOOKING: { readonly [K in WslcButtonId]: string } = {
  A25: 'Looking for stopped containers…',
  A26: 'Looking for unused images…',
  A27: 'Looking through the volumes… This can take several minutes.',
  all: 'Looking for containers, images and files… This can take several minutes.',
};

const CLEANS: { readonly [K in WslcId]: string } = { A25: 'Removing stopped containers', A26: 'Removing images', A27: 'Removing files in volumes' };
const LEVELS: Readonly<Record<NoticeLevel, ViewLevel>> = { info: 'none', warn: 'warn', error: 'critical' };

function startButton(id: WslcButtonId, enabled: boolean, again = false): WslcBlock['button'] {
  const first = id === 'all' ? START_ALL : START;

  return { label: again ? AGAIN : first, enabled, stops: false };
}

function blockedLine(blocked: string): readonly string[] {
  return blocked === '' ? [] : [`Not possible now: ${blocked.replace(/\.$/, '')}.`];
}

function lastLine({ lasts, now }: WslcFacts, id: WslcButtonId): readonly string[] {
  const last = lasts[id];

  return last === undefined ? [] : [`Last time, ${localTimeOf(last.at, now, 'today ')}: ${last.words}.`];
}

function working(id: WslcButtonId, step: LookStep): Shown {
  const lines = { looking: LOOKING[id], asking: 'The list is ready. Answer the question to go on.', starting: 'Starting…' };

  return { lines: [lines[step]], level: 'none', button: startButton(id, false), holds: true };
}

function ended(id: WslcButtonId, end: LookEnd, { blocked }: WslcFacts): Shown {
  return { lines: [...end.lines, ...(end.again ? blockedLine(blocked) : [])], level: LEVELS[end.level], button: end.again ? startButton(id, blocked === '', true) : undefined, holds: false };
}

function idle(id: WslcButtonId, facts: WslcFacts): Shown {
  return { lines: [IDLE_LINES[id], ...blockedLine(facts.blocked), ...lastLine(facts, id)], level: 'none', button: startButton(id, facts.blocked === ''), holds: false };
}

function isRunOf(id: WslcId, actions: readonly string[]): boolean {
  return actions.length === 1 && actions[0] === id;
}

/** A run of the timer holds several cleanups, and it is no run of a button. */
function cleansNow(id: WslcId, { running, entries }: WslcFacts): boolean {
  return entries.some(({ actions }) => isRunOf(id, actions)) || (running !== undefined && isQueuedOrLive(running) && isRunOf(id, running.actions));
}

function cleaning(id: WslcId, { entries, now }: WslcFacts): Shown {
  const since = entries.find(({ actions }) => isRunOf(id, actions))?.since;

  return { lines: [`${CLEANS[id]}${since === undefined ? '' : ` since ${localTimeOf(since, now, '')}`}. You can close this window.`], level: 'none', button: undefined, holds: true };
}

function resting(id: WslcButtonId, look: LookState, facts: WslcFacts): Shown {
  if (id !== 'all' && cleansNow(id, facts)) {
    return cleaning(id, facts);
  }

  return look.kind === 'ended' ? ended(id, look, facts) : idle(id, facts);
}

/** A look on another distribution of this WSL is not this one's; it only blocks the button. */
function here<T extends AllState>(state: T, distro: string): T | LookState {
  return state.kind !== 'idle' && state.distro !== distro ? { kind: 'idle' } : state;
}

function looked(id: WslcButtonId, look: LookState, facts: WslcFacts): Shown {
  return look.kind === 'idle' || look.kind === 'ended' ? resting(id, look, facts) : working(id, look.kind);
}

/** The parts that are done, the one that runs, and the button that lets no other one start. */
function partly({ part, since, done, left, stopping }: Extract<AllState, { kind: 'running' }>, now: number): Shown {
  const next = stopping ? ['The other parts do not start.'] : [];
  const close = left === 0 ? 'You can close this window.' : 'If you close this window, this part goes on and the others do not start.';

  return {
    lines: [...done, `${CLEANS[part]} since ${localTimeOf(new Date(since).toISOString(), now, '')}. ${close}`, ...next], level: 'none',
    button: left === 0 ? undefined : { label: STOP, enabled: !stopping, stops: true }, holds: true,
  };
}

function wholeBlock(facts: WslcFacts): WslcBlock {
  const state = here(facts.all, facts.distro);

  return { id: 'all', title: 'All three', ...(state.kind === 'running' ? partly(state, facts.now) : looked('all', state, facts)) };
}

export function wslcView(facts: WslcFacts): WslcView {
  const single = (id: WslcId): WslcBlock => ({ id, title: PART_TITLES[id], ...looked(id, here(facts.looks[id], facts.distro) as LookState, facts) });

  return { distro: facts.distro, blocks: [...WSLC_IDS.map(single), wholeBlock(facts)] };
}
