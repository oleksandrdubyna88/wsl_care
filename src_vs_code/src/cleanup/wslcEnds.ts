import { gb } from '../text/format';
import { safeText } from '../text/safeText';
import type { RunLine, RunRest, RunShow } from './runAnswers';
import type { RunResult } from './runFollower';
import { plural } from './runWords';
import type { WslcId } from './wslcParts';

/** How a run of one cleanup of WSL containers ended: what went, what stays and why. Pure. */

export interface PartEnd {
  /** In words, as it follows the name of the part. */
  readonly words: string;
  /** Everything that was chosen is gone. */
  readonly good: boolean;
  /** Nobody can say whether the run still goes on, so nothing may start beside it. */
  readonly unclear: boolean;
}

const WHAT: { readonly [K in WslcId]: string } = { A25: 'container', A26: 'image', A27: 'file' };
const REASON_MAX = 300;
/** At most this many of what stays are named. */
const NAMED = 5;

function bad(words: string, unclear = false): PartEnd {
  return { words, good: false, unclear };
}

function said(reason: string): string {
  return safeText(reason || 'the daemon gives no reason', REASON_MAX).replace(/\.$/, '');
}

const NO_REST: RunRest = { kept: [], changed: 0, reasons: [] };

function keptWords({ kept }: RunRest): readonly string[] {
  if (kept.length === 0) {
    return [];
  }
  const named = kept.slice(0, NAMED).map(({ name, why }) => `${safeText(name, REASON_MAX)} (${said(why)})`).join(', ');

  return [`${kept.length} ${kept.length === 1 ? 'stays' : 'stay'}: ${named}${kept.length > NAMED ? `, and ${kept.length - NAMED} more` : ''}`];
}

function changedWords({ changed }: RunRest): readonly string[] {
  return changed === 0 ? [] : [`${changed} ${changed === 1 ? 'was' : 'were'} not the same any more as in the list, so ${changed === 1 ? 'it stays' : 'they stay'}`];
}

function goneWords(id: WslcId, { count, freedBytes }: RunLine['actions'][number]): string {
  return `${plural(count, WHAT[id])} removed${freedBytes === 0 ? '' : `, ${gb(freedBytes)}`}`;
}

function doneEnd(id: WslcId, show: RunShow): PartEnd {
  const action = show.line?.actions.find((one) => one.id === id);

  return action === undefined ? bad('the run ended, and the daemon does not say what it removed') : ranEnd(id, action, show.rest);
}

function ranEnd(id: WslcId, action: RunLine['actions'][number], rest = NO_REST): PartEnd {
  const why = [...keptWords(rest), ...changedWords(rest), ...rest.reasons.map(said)];

  return { words: [goneWords(id, action), ...why].join('; '), good: action.status === 'ran' && why.length === 0, unclear: false };
}

type States = { readonly [K in Extract<RunShow['state'], { kind: 'known' }>['value']]: (id: WslcId, show: RunShow) => PartEnd };

const NOT_KNOWN = 'it is not known how it ended';

const STATES: States = {
  done: doneEnd,
  refused: (_id, show) => bad(`refused, nothing was removed: ${said(show.reason)}`),
  interrupted: (_id, show) => bad(`interrupted, a part may be removed: ${said(show.reason)}`, true),
  unknown: () => bad(NOT_KNOWN, true),
  queued: () => bad(NOT_KNOWN, true),
  running: () => bad(NOT_KNOWN, true),
};

export function endOfShow(id: WslcId, show: RunShow): PartEnd {
  return show.state.kind === 'known' ? STATES[show.state.value](id, show) : bad(NOT_KNOWN, true);
}

/** `undefined`: nobody saw the end. */
export function endOf(id: WslcId, result: RunResult | undefined): PartEnd {
  if (result === undefined) {
    return bad(NOT_KNOWN, true);
  }

  return result.kind === 'run' ? endOfShow(id, result.show) : endWithoutRun(result.kind);
}

function endWithoutRun(kind: RunResult['kind']): PartEnd {
  return kind === 'neverRan' ? bad('it never ran, so nothing was removed') : bad(NOT_KNOWN, true);
}
