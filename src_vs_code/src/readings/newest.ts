import type { Verdict } from '../client/outcome';
import type { Json } from '../panel/read';
import type { Snapshot } from '../state/outcomeStore';
import { VOLUMES, type VolumesReading } from '../volumes/newestVolumes';
import { datedOfWindows, datedReading, newestReading, type Dated, type ReadingRule, type Sides, type VerdictReading } from './newestReading';

/**
 * The checks that both WSL and the Windows program read: the volumes of Windows (#239) and its commit charge (#358). Every view and the
 * notification take their verdicts from here, so no two of them can show different readings. Pure.
 */

/** The commit charge is one figure, so a reading has it or has nothing: no newer one can lose a warning. */
const COMMIT: ReadingRule<VerdictReading> = { id: 'host.commit', of: (base) => base, measured: ({ verdict }) => verdict.level !== 'unknown', losesWarning: () => false };

/** `V` and `C` are what is known of the two checks. */
interface Both<V, C> {
  readonly volumes: V | undefined;
  readonly commit: C | undefined;
}

export type Newest = Both<VolumesReading, VerdictReading>;
export type DatedNewest = Both<Dated<VolumesReading>, Dated<VerdictReading>>;

/** The ids of these checks: a list of all verdicts must not take them from one side. */
export const TWICE_READ: ReadonlySet<string> = new Set([VOLUMES.id, COMMIT.id]);

function sidesOf({ status, statusAtMs, windowsStatus, windowsStatusAtMs, windowsKept }: Snapshot): { readonly volumes: Sides<VolumesReading>; readonly commit: Sides<VerdictReading> } {
  const said = { status, statusAtMs, windowsStatus, windowsStatusAtMs };

  return { volumes: { ...said, kept: windowsKept?.volumes }, commit: { ...said, kept: windowsKept?.commit } };
}

export function newestReadings(snapshot: Snapshot): Newest {
  const { volumes, commit } = sidesOf(snapshot);

  return { volumes: newestReading(VOLUMES, volumes), commit: newestReading(COMMIT, commit) };
}

/** The same with the time of each reading, and without those that were not measured. */
export function datedNewest(snapshot: Snapshot): DatedNewest {
  const { volumes, commit } = sidesOf(snapshot);

  return { volumes: datedReading(VOLUMES, volumes), commit: datedReading(COMMIT, commit) };
}

/** What the Windows program measured last of each check: the store keeps it when the next answer comes. */
export function measuredByWindows(snapshot: Snapshot): DatedNewest {
  const { volumes, commit } = sidesOf(snapshot);

  return { volumes: datedOfWindows(VOLUMES, volumes), commit: datedOfWindows(COMMIT, commit) };
}

function readingsIn(newest: Newest | undefined): readonly VerdictReading[] {
  return [newest?.volumes, newest?.commit].filter((reading) => reading !== undefined);
}

/** The newest readings in their place in the list; one that the list does not have comes last. */
function merged<T extends { readonly id?: unknown }>(verdicts: readonly T[], newest: readonly T[]): readonly T[] {
  return [...verdicts.map((verdict) => newest.find(({ id }) => id === verdict.id) ?? verdict), ...newest.filter(({ id }) => !verdicts.some((verdict) => verdict.id === id))];
}

/** The verdicts of an answer of this WSL, with the newest readings in them. */
export function withNewest(verdicts: readonly Verdict[], newest: Newest | undefined): readonly Verdict[] {
  return merged(verdicts, readingsIn(newest).map(({ verdict }) => verdict));
}

/** The same for the verdicts as the daemon wrote them. */
export function rawWithNewest(verdicts: readonly Json[], newest: Newest): readonly Json[] {
  return merged(verdicts, readingsIn(newest).map(({ raw }) => raw));
}
