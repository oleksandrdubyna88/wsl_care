import type { StatusAnswer, VerbOutcome } from '../client/outcome';
import { failureText } from '../failureText';
import type { Reading } from '../servers/machines';
import type { Snapshot } from '../state/outcomeStore';
import { capital } from '../text/format';
import { newestVolumes, type VolumesReading } from '../volumes/newestVolumes';

/**
 * The last `status` and `preview` that this WSL answered, kept while it does not answer: the side panel shows a machine's OWN old
 * figures then, and never those of another distribution. (The state of a server keeps its last answer itself: `ServerState.good`.)
 */

type Answered = Extract<VerbOutcome, { kind: 'answered' }>;

interface Kept {
  readonly answer: Answered & { readonly answer: StatusAnswer };
  readonly at: number;
  /** When it was received, on the clock of the store. */
  readonly statusAtMs: number | undefined;
}

/** The distribution is another one now, or the store forgot the former one. */
function isOther({ answer }: Kept, status: VerbOutcome | undefined): boolean {
  return status === undefined || ('distro' in status && status.distro !== answer.distro);
}

function isStatus(outcome: VerbOutcome | undefined): outcome is Kept['answer'] {
  return outcome?.kind === 'answered' && outcome.answer.verb === 'status';
}

function isAnswerOf(outcome: VerbOutcome | undefined, distro: string): boolean {
  return outcome?.kind === 'answered' && outcome.distro === distro;
}

/** Why the newest read has no answer, in a word or two. */
function failureOf(status: VerbOutcome | undefined): string {
  return status === undefined || status.kind === 'answered' ? '' : capital(failureText(status).label);
}

export class LastAnswers {
  private kept: Kept | undefined;
  private preview: VerbOutcome | undefined;
  private newest: VerbOutcome | undefined;
  /** The status that was there when the round began: until another one comes, the round still asks. */
  private asking: { readonly before: VerbOutcome | undefined } | undefined;

  constructor(snapshot: Snapshot, now: number) {
    this.take(snapshot, now);
  }

  /** A change of the store; true when what was known is of another distribution, and nothing of it may be shown any more. */
  take({ status, statusAtMs, preview, checking }: Snapshot, now: number): boolean {
    const other = this.forget(status);
    this.takeStatus(status, statusAtMs, now);
    this.takePreview(preview);
    this.takeRound(checking);

    return other;
  }

  /** The last answers in place of the failures. */
  shown(): Pick<Snapshot, 'status' | 'preview'> {
    return { status: this.kept?.answer, preview: this.preview };
  }

  /** The newest reading of the Windows volumes (#239). The last one of this WSL counts also while it does not answer. */
  volumes(snapshot: Snapshot): VolumesReading | undefined {
    const { kept } = this;

    return newestVolumes(kept === undefined ? snapshot : { ...snapshot, status: kept.answer, statusAtMs: kept.statusAtMs });
  }

  reading(): Reading {
    const { kept, newest, asking } = this;

    return { last: kept && { answer: kept.answer.answer, at: kept.at }, failure: failureOf(newest), reading: asking !== undefined && asking.before === newest };
  }

  private forget(status: VerbOutcome | undefined): boolean {
    const other = this.kept !== undefined && isOther(this.kept, status);
    if (other) {
      this.kept = undefined;
      this.preview = undefined;
    }

    return other;
  }

  private takeStatus(status: VerbOutcome | undefined, statusAtMs: number | undefined, now: number): void {
    if (status !== this.newest && isStatus(status)) {
      this.kept = { answer: status, at: now, statusAtMs };
    }
    this.newest = status;
  }

  /** Only a preview of the distribution whose status is kept. */
  private takePreview(preview: VerbOutcome | undefined): void {
    const { kept } = this;
    if (kept !== undefined && isAnswerOf(preview, kept.answer.distro)) {
      this.preview = preview;
    }
  }

  private takeRound(checking: boolean): void {
    this.asking = checking ? this.asking ?? { before: this.newest } : undefined;
  }
}
