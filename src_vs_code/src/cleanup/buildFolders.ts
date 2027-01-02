import type { HeldPreview } from '../root/rootOutcome';
import { judged, type Judged } from './buildPreview';
import type { Ask, LookRequest, LookSpec, ShownSettings, Told } from './lookAndClean';
import { firstModal } from './modalText';
import type { NoticeLevel } from './resultText';

/** What is special about the look for old build folders (A24): its age, which the daemon repeats in its answer, and its words. */

/** The setting of the age. */
export const AGE_KEY = 'buildOutput.olderThanDays';

const NO_AGE: Told = { lines: ['The age could not be read again, so nothing was removed.'], level: 'warn', again: true };

/** Another age is on the machine than on the page: another look would fail in the same way until the page reads the age again. */
function otherAge(now: unknown, days: unknown): Told {
  return typeof now === 'number'
    ? { lines: [`The age is ${now} days now, and the page showed ${String(days)}. Nothing was removed. Press Read again, and look at the age before you clean.`], level: 'warn', again: false }
    : NO_AGE;
}

const LEVELS: Readonly<Record<'nothing' | 'partial' | 'failed', NoticeLevel>> = { nothing: 'info', partial: 'warn', failed: 'error' };

function notReady(answer: Exclude<Judged, { kind: 'ready' }>, days: number): Told {
  return answer.kind === 'otherAge' ? otherAge(answer.days, days) : { lines: answer.lines, level: LEVELS[answer.kind], again: true };
}

/** `server`: the alias of the server that this machine is, or `undefined` for this WSL. */
export function buildFoldersSpec(server: string | undefined, ask: Pick<Ask, 'confirm'>): LookSpec {
  const daysOf = ({ shown }: LookRequest): number => Number(shown[AGE_KEY]);

  return {
    title: 'Old build folders',
    judge: (preview, request) => {
      const answer = judged(preview, daysOf(request), server);

      return answer.kind === 'ready' ? undefined : notReady(answer, daysOf(request));
    },
    ask: async (held: HeldPreview) => ((await ask.confirm(firstModal(held, false, server === undefined ? undefined : 'this server'))) ? { held } : undefined),
    moved: (now: ShownSettings | undefined, request) => otherAge(now?.[AGE_KEY], request.shown[AGE_KEY]),
  };
}
