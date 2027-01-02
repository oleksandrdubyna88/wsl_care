import type { EnumRead } from '../client/enumValue';
import type { DaemonVersion, Failure } from '../client/outcome';
import type { DistroTarget } from '../wsl/distroTarget';
import type { ActionId, ActionIds, EntryId, RunId, ShownKey, ShownProcess, VolumeName } from './rootIds';

/**
 * What a root call through the cleanup controller ends in (E6.S2). Each way it can fail is its own kind, because each wants
 * its own sentence (`rootFailureText.ts`) and, from E6.S3, its own button state — none of them is "an error happened".
 * The read-only client's `Failure` kinds pass through unchanged (a stopped distribution, a missing daemon, a refusal).
 */

/** The `running.state` values of the E6.S0 contract; another value reads as "unknown (<value>)" (`readEnum`). */
export const RUNNING_STATES = ['none', 'queued', 'live', 'wedged', 'dead', 'unknown', 'unreadable'] as const;

type RunningState = (typeof RUNNING_STATES)[number];

/** `status.running`, as far as the root paths read it. */
export interface RunningBlock {
  readonly state: EnumRead<RunningState>;
  readonly runId: RunId | undefined;
  readonly trigger: string;
  readonly actions: readonly string[];
  readonly reason: string;
  /** The action in flight (`current`), when the daemon names one. */
  readonly current: string;
  /** The run's process — reported for live and wedged runs only (E6.S0 review S3); a stop the daemon cannot make shows it. */
  readonly pid: number | undefined;
}

export type RootFailure =
  | Failure
  /** Another root operation of this window is still in flight in that distribution (host-side, plan §15j m9). */
  | { readonly kind: 'rootBusy'; readonly distro: string }
  /** The daemon does not ADVERTISE what this op needs: "Update daemon" (the capabilities decide, the version is the message — §15j M5). */
  | { readonly kind: 'actionsUnavailable'; readonly version: string; readonly minimum: string; readonly missing: readonly string[] }
  /** An id outside the compiled registry ∩ `status.actions`, or none at all; nothing was started. */
  | { readonly kind: 'idsRefused'; readonly refused: readonly string[]; readonly allowed: readonly ActionId[] }
  /** A run id the daemon would never write; nothing was started. */
  | { readonly kind: 'runIdRefused' }
  /** The root check (`-u root … --version`) did not answer: the actions are greyed "needs root" (§15j m4). */
  | { readonly kind: 'rootRefused'; readonly reason: Failure }
  /** A confirm of a preview this controller never issued. */
  | { readonly kind: 'previewNotHeld' }
  /** The distribution changed between the preview and its confirm. */
  | { readonly kind: 'distroChanged'; readonly previewed: string; readonly now: string }
  /** A4's shown list cannot be held or confirmed (a bad name, a count it does not match, none at all). */
  | { readonly kind: 'shownListInvalid'; readonly reason: string }
  /** E10.S2b: the entry ids a restore was asked for are not a list the daemon takes (none, one twice, a bad id, too many); nothing was started. */
  | { readonly kind: 'entriesRefused'; readonly reason: string }
  /** E10.S2b: A20's preview cannot be held or confirmed (a bad or repeated shown id, a count it does not match, a list the daemon cut). */
  | { readonly kind: 'restoreListInvalid'; readonly reason: string }
  /** Exit 2 on a confirm that piped a list on stdin (A4's names, A20's entries; its 10 s ceiling, a bad line): nothing was started — a retry is offered (§15k #19). */
  | { readonly kind: 'shownListRefused'; readonly messages: readonly string[] }
  /** 69: no systemd — there is no synchronous fallback (§15j B2). */
  | { readonly kind: 'detachUnavailable'; readonly messages: readonly string[] }
  /** 71: the unit would not start; its request was removed. */
  | { readonly kind: 'detachStartFailed'; readonly messages: readonly string[] }
  /** 73: the request folder's budget is full. */
  | { readonly kind: 'queueFull'; readonly messages: readonly string[] }
  /** 75: a run is acting or queued — with the `running` block read right after. */
  | { readonly kind: 'busy'; readonly messages: readonly string[]; readonly running: RunningBlock | undefined }
  /** 76: a wedged (or uninspectable) run holds the lock — with the `running` block. */
  | { readonly kind: 'wedged'; readonly messages: readonly string[]; readonly running: RunningBlock | undefined }
  /** 77: the daemon says it needs root. */
  | { readonly kind: 'needsRoot'; readonly messages: readonly string[] }
  /** The same exit on a server: the account of its alias may not clean there. */
  | { readonly kind: 'accountRefused'; readonly server: string }
  /** 78: the installation is observe-only. */
  | { readonly kind: 'observeOnly'; readonly messages: readonly string[] }
  /** 79: the daemon's running state cannot be read. */
  | { readonly kind: 'stateUnreadable'; readonly messages: readonly string[] }
  /** 80: no request names the run. */
  | { readonly kind: 'requestGone'; readonly messages: readonly string[] }
  /** 82: the run's request could not be used — recorded refused and removed; nothing ran. */
  | { readonly kind: 'requestUnusable'; readonly messages: readonly string[] }
  /** 83 (E14 S6): the machine is too busy to start heavy work — `busy` only, never a root path's answer. */
  | { readonly kind: 'machineBusy'; readonly messages: readonly string[] }
  /** 84 (WR-D3): a Windows task's worker was ended at its deadline with its whole tree — `tasks run` only, never a root path's answer. */
  | { readonly kind: 'taskEnded'; readonly messages: readonly string[] }
  /** 3: an action failed. */
  | { readonly kind: 'actionFailed'; readonly messages: readonly string[] }
  /** 4: the records cannot be read. */
  | { readonly kind: 'recordsUnreadable'; readonly messages: readonly string[] };

/**
 * A shown list as the preview held it — A4's volume names, or (S7b.2b) A21's `pid:start` processes: every entry validated, the
 * total the daemon counted, whether the list was capped. ONE shape for both, so the two cannot drift apart.
 */
export interface ShownSelection<T extends string = VolumeName> {
  readonly names: readonly T[];
  readonly count: number;
  readonly truncated: boolean;
  /** The cap in force when it was previewed (`shownCap`) — what the modal names when the list was cut. */
  readonly cap: number;
}

/**
 * A20's shown entries as the preview held them (E10.S2b) — the SAME shape as A4's and A21's lists: every id validated, the total the
 * daemon counted, whether the cap in force cut the list. A cut list is never confirmed as the whole (the plan round's #0).
 */
export type RestoreSelection = ShownSelection<EntryId>;

/** One image of A26's preview. */
export interface ShownImage {
  readonly key: ShownKey;
  readonly name: string;
  readonly bytes: number;
  readonly lastKnownUse: string;
  /** The daemon watched all that time, so it knows that nothing used it later. */
  readonly watched: boolean;
}

/** One file of A27's preview. */
export interface ShownFile {
  readonly key: ShownKey;
  readonly volume: string;
  readonly path: string;
  readonly bytes: number;
  readonly lastRecordedRead: string;
}

/** A volume of A27's preview. */
export interface ShownVolume {
  readonly name: string;
  /** Each read of it left a date, and no program can hold a file of it open. Any other word of the daemon is no. */
  readonly known: boolean;
  /** What a person must read before choosing files there, or `''`. */
  readonly warning: string;
}

/** What a person may tick: all of it, or the first of it when the daemon cut the list. */
export interface TickList {
  readonly images: readonly ShownImage[];
  readonly files: readonly ShownFile[];
  readonly volumes: readonly ShownVolume[];
  readonly truncated: boolean;
}

/** One listed item of a preview (the daemon's `ActionItem`): A13's agents, A4's volumes. Every string is the daemon's, unsanitised here. */
export interface PreviewItem {
  readonly name: string;
  readonly bytes: number | undefined;
  readonly note: string;
}

/**
 * One action of a preview, as far as the host reads it — what its confirmation modal shows (E6.S3): what it removes, how
 * many and how large, and the names of the first items the daemon listed (at most 20, its `MaxItems`). Every string is the
 * daemon's, unsanitised here: `cleanup/modalText.ts` makes it printable and short before a native modal shows it.
 */
export interface PreviewedAction {
  readonly id: ActionId;
  readonly status: string;
  readonly reason: string;
  readonly what: string;
  /** `preview.available`: false when the daemon could not read what it would remove (`reason` then says why). */
  readonly available: boolean;
  readonly count: number | undefined;
  readonly bytes: number | undefined;
  /** The names of the items the preview listed, in its order. */
  readonly items: readonly string[];
  /** Every item the preview listed, whole (E10.S1b): its name, its bytes when the daemon gave them, its note. */
  readonly details: readonly PreviewItem[];
  /** The daemon's `preview.basis` (S7b.2b): how it read and judged — for A21, every kept relay with its reason. */
  readonly basis?: string;
}

/**
 * A preview the controller TOOK and holds: a confirm may only name one of these (`previewNotHeld` otherwise), and A4's
 * names come from here and nowhere else (plan §15j B1) — never from a webview or a caller.
 */
export interface HeldPreview {
  readonly distro: string;
  /** E18.W1a: the target this preview was taken for — its confirm goes to THIS distribution, never to whichever the setting names by then. */
  readonly target: DistroTarget;
  readonly ids: ActionIds;
  readonly actions: readonly PreviewedAction[];
  readonly a4: ShownSelection | undefined;
  /** S7b.2b: A21's processes as its preview showed them — what an A21 confirm passes as `--process`, from here and nowhere else. */
  readonly processes?: ShownSelection<ShownProcess> | undefined;
  /** E10.S2b: A20's shown entries — what its confirm pipes back, and nothing else; absent for every other preview. */
  readonly restore?: RestoreSelection | undefined;
  /** What a preview of A26 or A27 offers; a confirm carries the keys that the person ticked, each out of this list. */
  readonly ticks?: TickList | undefined;
  readonly takenAtMs: number;
  readonly productVersion: string | undefined;
}

export type PreviewOutcome = { readonly kind: 'previewed'; readonly preview: HeldPreview } | RootFailure;

/** What a detached run, a stop or a full check was handed off as. */
export type HandOffOutcome =
  /** The daemon wrote the request and started the unit (`result: accepted`). */
  | { readonly kind: 'accepted'; readonly runId: RunId; readonly unit: string; readonly productVersion: string | undefined }
  /** The answer was unknown (a timeout, a kill, `result: unknown`, a value this build does not know) and the run was SEEN queued or live. */
  | { readonly kind: 'acceptedObserved'; readonly runId: RunId | undefined; readonly running: RunningBlock }
  /** Unknown, and followed for the bound without seeing it: E6.S3 keeps the run id (when there is one) and asks `runs show`. */
  | { readonly kind: 'outcomeUnknown'; readonly runId: RunId | undefined; readonly reason: string; readonly followed: FollowCount | undefined; readonly otherRun: RunningBlock | undefined }
  /** `act --stop` was taken (`result: stopping`). */
  | { readonly kind: 'stopping'; readonly runId: RunId; readonly unit: string }
  | RootFailure;

/** How a follow went: the status polls made, and how many answered for this distribution. */
interface FollowCount {
  readonly polls: number;
  readonly answered: number;
}

export type RootCheckOutcome = { readonly kind: 'rootOk'; readonly distro: string; readonly version: DaemonVersion } | RootFailure;
