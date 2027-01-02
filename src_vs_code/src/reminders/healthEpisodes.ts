import { isJson, num } from '../panel/read';
import type { Bad, Finding } from './healthFindings';

/**
 * When a check BECAME bad (#221): one episode for each check and level, told one time. Pure.
 *
 * An episode begins when the check is bad for the first time, or bad again after it was calm for {@link CALM_MS}. A value that moves up
 * and down near its limit is never calm for so long, so all its changes are ONE episode, also when that goes on for a day. A band
 * around the limit would need the limit and the unit of each check, and the daemon gives both only as text. The time works for all.
 *
 * `critical` is bad for both levels, so a check that goes from critical to a warning begins nothing, and one that goes on from a warning
 * to critical begins its critical episode.
 */

/** Most figures are measured at every poll (2 minutes), so an hour is no jitter. A full check is 4 hours after the last one, so each of its changes counts. */
export const CALM_MS = 3_600_000;

/** Where a check stands at one level, and since when by the time of the measurement. */
interface Phase {
  readonly bad: boolean;
  readonly since: number;
}

/** The phase of each `<level>:<id>` that was bad at least once. The ids are the daemon's fixed set, so it does not grow. */
export type Phases = Readonly<Record<string, Phase>>;

const BAD: Readonly<Record<Bad, readonly Finding['level'][]>> = { critical: ['critical'], warn: ['warn', 'critical'] };
const LEVELS = Object.keys(BAD) as readonly Bad[];

/** What another build or another window stored: anything that is no phase is nothing. */
export function phasesOf(stored: unknown): Phases {
  return Object.fromEntries(Object.entries(isJson(stored) ? stored : {}).flatMap(([key, value]) => {
    const since = num(value, 'since');

    return since === undefined || !isJson(value) ? [] : [[key, { bad: value.bad === true, since }]];
  }));
}

/** A phase from the future: the clock of this PC was corrected meanwhile, so it began no later than this measurement. */
function corrected(phase: Phase | undefined, measuredAt: number, now: number): Phase | undefined {
  return phase !== undefined && phase.since > now ? { ...phase, since: measuredAt } : phase;
}

/** A check that was never bad needs no phase. An older measurement than the last change changes nothing. */
function next(phase: Phase | undefined, bad: boolean, measuredAt: number): Phase | undefined {
  const { bad: was, since } = phase ?? { bad: false, since: measuredAt };

  return was === bad || measuredAt < since ? phase : { bad, since: measuredAt };
}

function begins(before: Phase | undefined, after: Phase): boolean {
  return after.bad && (before === undefined || after.since - before.since >= CALM_MS);
}

interface Judged {
  readonly phases: Phases;
  /** The findings whose episode begins now, each one time, at its own level. */
  readonly began: readonly Finding[];
}

function judgeOne({ phases, began }: Judged, finding: Finding, now: number): Judged {
  const steps = LEVELS.flatMap((level) => {
    const key = `${level}:${finding.id}`;
    const before = corrected(phases[key], finding.measuredAt, now);
    const after = next(before, BAD[level].includes(finding.level), finding.measuredAt);

    return after === undefined ? [] : [{ key, after, begins: begins(before, after) }];
  });

  return {
    phases: { ...phases, ...Object.fromEntries(steps.map(({ key, after }) => [key, after])) },
    began: steps.some((step) => step.begins) ? [...began, finding] : began,
  };
}

export function judge(phases: Phases, findings: readonly Finding[], now: number): Judged {
  return findings.reduce<Judged>((judged, finding) => judgeOne(judged, finding, now), { phases, began: [] });
}
