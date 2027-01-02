import type { TempGroup, TempPreview, TempPreviewResult, TempVerdict } from '../client/tempPreview';
import { localTimeOf, sizeText } from '../text/format';
import { safeText } from '../text/safeText';
import { entries, logicalSize } from '../windowsTasks/cleanupPrompts';
import { days } from '../windowsTasks/cleanupState';
import type { LookState } from '../windowsTasks/cleanupReads';
import type { CleaningGroup, CleaningLine, CleaningList } from './cleaningView';

/** The look at the temp folder in words. A look that was refused or stopped has no result, and is never told as "nothing old was found". */

const TEXT_MAX = 400;
const GROUPS_MAX = 100;
const PATHS_MAX = 100;

const ADMIN = 'Not possible now: VS Code runs as an administrator. Start VS Code normally. If UAC is off, switch it on. Do not use the built-in account Administrator.';

const FAILED: { readonly [K in Exclude<TempPreviewResult['kind'], 'looked'>]: (result: Extract<TempPreviewResult, { kind: K }>) => string } = {
  elevated: () => ADMIN,
  timedOut: ({ timeoutMs }) => `The look did not end in ${Math.round(timeoutMs / 1000)} seconds and was stopped. No result is shown. You can give it more time: setting wslCare.timeouts.windowsTempPreviewSeconds.`,
  wrongSide: ({ reason }) => `The look failed: ${reason}`,
  unavailable: ({ reason }) => `The look is not possible here: ${reason}`,
  failed: ({ reason }) => `The look failed: ${reason}`,
};

function staying({ counts }: TempPreview): string {
  const stay = Math.max(0, counts.total - counts.eligible - counts.deferred);

  return `${entries(stay)} ${stay === 1 ? 'stays' : 'stay'}.`;
}

function foundText(preview: TempPreview): string {
  const { counts, bytes } = preview;
  const more = counts.deferred > 0 ? `More names wait for the runs after it: ${entries(counts.deferred)}.` : staying(preview);

  return counts.eligible === 0 ? `nothing old enough was found. ${more}` : `${entries(counts.eligible)} can go${counts.deferred > 0 ? ' in the next run' : ''}, ${logicalSize(bytes)}. ${more}`;
}

function previewLine(preview: TempPreview, looked: string): CleaningLine {
  return preview.refusal === ''
    ? { text: `${looked}: ${foundText(preview)}`, level: 'none' }
    : { text: `${looked}: the program refuses to clean here. Nothing can go. ${safeText(preview.refusal, TEXT_MAX)}`, level: 'warn' };
}

/** One line about the last look of this window, or none before the first one. */
export function lookLines(look: LookState, now: number): CleaningLine[] {
  if (look.kind !== 'done') {
    return look.kind === 'none' ? [] : [{ text: 'Looking through your temp folder… This can take three minutes.', level: 'none' }];
  }
  const { result, atUtcMs } = look;
  if (result.kind !== 'looked') {
    return [{ text: safeText((FAILED[result.kind] as (r: TempPreviewResult) => string)(result), TEXT_MAX), level: 'warn' }];
  }

  return [previewLine(result.preview, `Looked ${localTimeOf(new Date(atUtcMs).toISOString(), now, 'today ')}`)];
}

// ---- the list ----

function groupOf({ verdict, pattern, count, bytes, paths }: TempGroup): CleaningGroup {
  const named = paths.slice(0, PATHS_MAX).map((path) => safeText(path, TEXT_MAX));
  const rest = count - named.length;

  return { id: `${verdict} ${safeText(pattern, TEXT_MAX)}`, title: `${safeText(pattern, TEXT_MAX)}: ${entries(count)}, ${sizeText(bytes)}`, paths: named, more: rest > 0 ? `and ${rest.toLocaleString('en-US')} more` : '' };
}

function listOf({ groups, notShown }: TempPreview, verdict: TempVerdict, title: string): CleaningList[] {
  const all = groups.filter((group) => group.verdict === verdict);
  const hidden = Math.max(0, all.length - GROUPS_MAX) + notShown[verdict];

  return all.length === 0 ? [] : [{ title, groups: all.slice(0, GROUPS_MAX).map(groupOf), more: hidden > 0 ? `and ${hidden} more groups of names` : '' }];
}

function otherTitle({ limited }: TempPreview): string {
  return limited ? 'Old enough, but not on the list (they stay). The look ran out of time here, so there can be more' : 'Old enough, but not on the list (they stay)';
}

/** A look whose folder was refused has no list. */
export function lookLists(preview: TempPreview | undefined): CleaningList[] {
  if (preview === undefined || preview.refusal !== '') {
    return [];
  }

  return [
    ...listOf(preview, 'eligible', `Can go: ${entries(preview.counts.eligible)}, ${logicalSize(preview.bytes)}`),
    ...listOf(preview, 'wouldBeEligible', otherTitle(preview)),
  ];
}

function some(count: number, what: string): string[] {
  return count > 0 ? [`${entries(count)} ${what}`] : [];
}

/** What else stays, and why. */
export function staysText(preview: TempPreview | undefined): string {
  if (preview === undefined || preview.refusal !== '') {
    return '';
  }
  const { counts, excluded, olderThanDays } = preview;
  const parts = [
    ...some(counts.young, `younger than ${days(olderThanDays)}`),
    ...excluded.slice(0, GROUPS_MAX).map(({ reason, count }) => `${entries(count)}: ${safeText(reason, TEXT_MAX)}`),
    ...some(counts.unknown + counts.changed, 'that could not be judged'),
  ];

  return parts.length === 0 ? '' : `Also stays: ${parts.join('; ')}.`;
}

export function previewOf(look: LookState): TempPreview | undefined {
  return look.kind === 'done' && look.result.kind === 'looked' ? look.result.preview : undefined;
}
