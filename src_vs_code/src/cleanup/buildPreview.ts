import type { HeldPreview, PreviewedAction } from '../root/rootOutcome';
import { gb } from '../text/format';
import { safeText } from '../text/safeText';

/**
 * What the daemon's preview of A24 (old build folders) says, and what follows from it. The daemon gives the age, the limit that cut the
 * look and the projects that stay only as sentences (`OldBuildOutput.cs`); `buildFolders.test.ts` fails when they change. Without an age
 * that is understood there is no question, and none after a look at a part, whatever limit it names. An unknown reason to stay is shown as
 * the daemon says it. Pure.
 */

/** The action of the old build folders. It runs alone. */
export const BUILD_FOLDERS = 'A24';

const TEXT_MAX = 400;

/** Why a project stays (`KeepReasons` of the daemon), as it follows a number of projects. */
const STAYS: Readonly<Record<string, string>> = {
  'younger than the age limit': 'younger',
  'git tracks a file in it': 'with a file that git tracks',
  'no .gitignore of the repository covers it': 'that no .gitignore covers',
  'git gave no answer about it': 'that git gave no answer about',
  'holds a database, a key or an .env file': 'with a database, a key or an .env file',
  'holds a publish folder, which a build does not write again': 'with a publish folder',
  'holds a file directly in bin': 'with a file directly in bin',
  'holds a git repository': 'with a git repository inside',
  'holds a file that nothing proves a build writes again': 'with a file that a build may not write again',
  "the SDK's record of the build is missing": 'without a record of the build',
  'holds a link or something that could not be read': 'with a link or something that could not be read',
  'a process uses it': 'in use',
  'a start-up file or a link names it': 'that a start-up file or a link names',
  'the processes could not be looked through': 'because the running programs could not be looked through',
  'a start-up file could not be read': 'because a start-up file could not be read',
};

export type Judged =
  | { readonly kind: 'ready' }
  /** The daemon looked with another age than the page showed; `undefined` when it does not say which. */
  | { readonly kind: 'otherAge'; readonly days: number | undefined }
  | { readonly kind: 'nothing' | 'partial' | 'failed'; readonly lines: readonly string[] };

export function projects(count: number): string {
  return `${count} project${count === 1 ? '' : 's'}`;
}

export function buildActionOf(preview: HeldPreview): PreviewedAction | undefined {
  return preview.actions.find((action) => action.id === BUILD_FOLDERS);
}

function daysOf(what: string): number | undefined {
  const days = /, unchanged for (\d{1,4}) days,/.exec(what)?.[1];

  return days === undefined ? undefined : Number(days);
}

/** The setting whose limit cut the look, `''` when a part was looked at for a cause that is not understood, or `undefined` for a whole look. */
function limitOf(basis = ''): string | undefined {
  const part = /only a part was looked at(?: before the limit (\S+) was reached)?/.exec(basis);

  return part === null ? undefined : part[1] ?? '';
}

/** "Projects that stay: 9 younger, 2 with a publish folder." — or `''`. A reason that is not known here is shown as the daemon says it. */
export function staysLine(basis = ''): string {
  const [, ...after] = basis.split(/^kept: |; kept: /);

  return after.map(staying).at(-1) ?? '';
}

function staying(kept: string): string {
  const parts = [...kept.matchAll(/(\d+) \([\d.]+ GB\) (.+?)(?=, \d+ \([\d.]+ GB\) |$)/g)].map(([, count, reason = '']) => `${count} ${Object.hasOwn(STAYS, reason) ? STAYS[reason] : reason}`);

  return `Projects that stay: ${safeText(parts.join(', ') || kept, TEXT_MAX)}.`;
}

function some(...lines: readonly string[]): readonly string[] {
  return lines.filter((line) => line !== '');
}

function failed(reason: string): Judged {
  return { kind: 'failed', lines: [`Looking did not work: ${safeText(reason, TEXT_MAX)}. Nothing was removed.`] };
}

const LIMITS: Readonly<Record<string, string>> = { 'buildOutput.scanMaxSeconds': 'the time limit was reached', 'buildOutput.scanMaxEntries': 'there are too many files' };

/** The settings of a server are not changed from the page. */
function raiseLine(limit: string, server: string | undefined): string {
  const where = server === undefined ? 'under "All other settings"' : `in /etc/wsl-care/config.json on ${server}, as root`;

  return limit === '' ? '' : `If it happens again, raise ${safeText(limit, TEXT_MAX)} ${where}.`;
}

function partial(limit: string, { count, bytes }: Figures, server: string | undefined): Judged {
  const why = Object.hasOwn(LIMITS, limit) ? LIMITS[limit] : 'a limit was reached';
  const found = count === 0 ? 'No project could go so far.' : `${projects(count)}, ${gb(bytes)} could go so far.`;


  return { kind: 'partial', lines: some(`Not everything was looked at: ${why}. ${found} Nothing was removed.`, raiseLine(limit, server)) };
}

function nothing(action: PreviewedAction, days: number): Judged {
  // The daemon names a cause of its own when everything stays, whatever its age.
  const everything = action.reason.startsWith('nothing is removed, because ') ? `Nothing can go now: ${safeText(action.reason, TEXT_MAX)}.` : `Nothing to clean. No build folder is older than ${days} days and safe to remove.`;

  return { kind: 'nothing', lines: some(everything, staysLine(action.basis)) };
}

interface Figures {
  readonly count: number;
  readonly bytes: number;
}

/** What the daemon answered as a figure, or `undefined` when one of both is missing. */
function figures(action: PreviewedAction): Figures | undefined {
  return action.count === undefined || action.bytes === undefined ? undefined : { count: action.count, bytes: action.bytes };
}

function found(action: PreviewedAction, days: number, server: string | undefined): Judged {
  const sizes = figures(action);
  if (sizes === undefined) {
    return failed('the daemon did not say how much it found');
  }
  const limit = limitOf(action.basis);

  return limit === undefined ? whole(action, sizes.count, days) : partial(limit, sizes, server);
}

function whole(action: PreviewedAction, count: number, days: number): Judged {
  return count === 0 ? nothing(action, days) : ready(action);
}

/** A reason beside something to remove is a refusal: the run would not remove it. */
function ready(action: PreviewedAction): Judged {
  return action.reason === '' ? { kind: 'ready' } : failed(action.reason);
}

/** Whether the person may be asked; `days` is the age that the page showed, `server` the alias of a server. */
export function judged(preview: HeldPreview, days: number, server?: string): Judged {
  const action = buildActionOf(preview);

  return action === undefined ? failed('the daemon did not describe the old build folders') : judgedAction(action, days, server);
}

function judgedAction(action: PreviewedAction, days: number, server: string | undefined): Judged {
  if (!action.available) {
    return failed(action.reason);
  }
  const looked = daysOf(action.what);

  return looked === days ? found(action, days, server) : { kind: 'otherAge', days: looked };
}
