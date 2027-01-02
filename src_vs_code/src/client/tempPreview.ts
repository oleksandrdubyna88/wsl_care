import type { ProcessResult } from '../process/runner';
import { DAEMON_EXIT } from './exitCodes';
import type { JsonObject } from './outcome';
import { bodyOf, dispatch, dryOf, Fields, said, wrongSide, type DryState, type NotAnswered } from './windowsTasks';

/**
 * `tasks preview cleanup --json`, read: what the cleanup of the Windows temp folder would do now (`TempPreviewReport` of the daemon). Typed
 * from the exit code and the JSON together, like every answer of the Windows program (`windowsTasks.ts`). Pure.
 */

const VERDICTS = ['eligible', 'wouldBeEligible'] as const;

export type TempVerdict = (typeof VERDICTS)[number];

/** The entries that one pattern selects: all of them counted, the first ones named. */
export interface TempGroup {
  readonly verdict: TempVerdict;
  readonly pattern: string;
  readonly count: number;
  readonly bytes: number;
  readonly paths: readonly string[];
  readonly more: number;
}

interface TempCounts {
  readonly eligible: number;
  readonly young: number;
  readonly unknown: number;
  readonly changed: number;
  readonly deferred: number;
  readonly total: number;
}

export interface TempPreview {
  /** The temp folder; empty when the daemon refused it. */
  readonly folder: string;
  /** Why the daemon would clean nothing here, or `''`. */
  readonly refusal: string;
  readonly observeOnly: boolean;
  readonly olderThanDays: number;
  readonly dry: DryState;
  readonly counts: TempCounts;
  readonly bytes: number;
  readonly excluded: readonly { readonly reason: string; readonly count: number }[];
  readonly groups: readonly TempGroup[];
  /** The groups that the daemon left out of its answer. */
  readonly notShown: { readonly [V in TempVerdict]: number };
  /** The look at the names outside the list ran out of its time or its budget. */
  readonly limited: boolean;
}

export type TempPreviewResult =
  | { readonly kind: 'looked'; readonly preview: TempPreview }
  /** Exit 81: this VS Code, and so the program, runs as an administrator. */
  | { readonly kind: 'elevated' }
  | { readonly kind: 'timedOut'; readonly timeoutMs: number }
  | { readonly kind: 'wrongSide'; readonly reason: string }
  | NotAnswered;

function groupOf(fields: Fields): TempGroup[] {
  const verdict = fields.string('verdict');
  const known = VERDICTS.find((v) => v === verdict);
  const group = { pattern: fields.sentence('pattern'), count: fields.integer('count'), bytes: fields.integer('bytes'), paths: fields.strings('paths'), more: fields.integer('more') };

  return known === undefined ? [] : [{ verdict: known, ...group }];
}

function countsOf(c: Fields): TempCounts {
  return { eligible: c.integer('eligible'), young: c.integer('young'), unknown: c.integer('unknown'), changed: c.integer('changed'), deferred: c.integer('deferred'), total: c.integer('total') };
}

function previewOf(body: JsonObject): TempPreview | string {
  // The daemon calls the folder `root`.
  const fields = new Fields({ ...body, folder: body.root }, '');
  const preview: TempPreview = {
    folder: fields.string('folder'),
    refusal: fields.sentence('refusal'),
    observeOnly: fields.boolean('observeOnly'),
    olderThanDays: fields.integer('olderThanDays'),
    dry: fields.object('dry', dryOf),
    counts: fields.object('counts', countsOf),
    bytes: fields.integer('eligibleBytes'),
    excluded: fields.list('excludedByReason', (e) => ({ reason: e.sentence('reason'), count: e.integer('count') })),
    groups: fields.list('groups', groupOf).flat(),
    notShown: fields.object('groupsNotShown', (n) => ({ eligible: n.integer('eligible'), wouldBeEligible: n.integer('wouldBeEligible') })),
    limited: fields.boolean('wouldBeEligibleLimited'),
  };

  return fields.problem !== '' ? fields.problem : taskProblem(fields) || preview;
}

function taskProblem(fields: Fields): string {
  return fields.string('task') === 'cleanup' ? '' : 'the answer is not for the cleanup of the temp folder';
}

function looked(stdout: Buffer): TempPreviewResult {
  const read = bodyOf(stdout);
  if (!('body' in read)) {
    return read;
  }
  const preview = previewOf(read.body);

  return typeof preview === 'string' ? { kind: 'failed', reason: preview } : { kind: 'looked', preview };
}

/** A finished `tasks preview cleanup`. Only exit 0 with a whole answer is a look; a look that was stopped has no result at all. */
export function tempPreviewOf(result: ProcessResult): TempPreviewResult {
  if (result.kind === 'timedOut') {
    return { kind: 'timedOut', timeoutMs: result.timeoutMs };
  }

  return dispatch<TempPreviewResult>(result, {
    [DAEMON_EXIT.ok]: (exited) => looked(exited.stdout),
    [DAEMON_EXIT.usage]: wrongSide,
    [DAEMON_EXIT.notAsRoot]: () => ({ kind: 'elevated' }),
    [DAEMON_EXIT.observeOnly]: (exited) => ({ kind: 'failed', reason: said(exited.stderr, 'the settings of the Windows program have an error') }),
  });
}
