import { INSTALL_DAEMON, versionAtLeast } from '../client/handshake';
import type { VerbOutcome } from '../client/outcome';
import { isJson, list, num, text, type Json } from '../panel/read';
import { sizeText } from '../text/format';

/**
 * What the person must be told although nothing failed (#216): the daemon in the distribution is older than the release this
 * extension installs, and dry run is on, so the timer cleans nothing. Both were silent once: an old daemon made 315 runs in 68
 * days and freed 0 bytes. Pure.
 */

export interface Reminder {
  readonly id: 'oldDaemon' | 'dryRun';
  readonly text: string;
}

export interface OldDaemon {
  readonly installed: string;
  readonly available: string;
}

function releaseOf(status: VerbOutcome | undefined): string | undefined {
  if (status?.kind !== 'answered') {
    return undefined;
  }

  return status.daemonVersion.kind === 'release' ? status.daemonVersion.parts.join('.') : undefined;
}

/** The installed release when it is below `available`. A build from source is no release, so it is never old. */
export function oldDaemonOf(status: VerbOutcome | undefined, available: string = INSTALL_DAEMON): OldDaemon | undefined {
  const installed = releaseOf(status);

  return installed === undefined || versionAtLeast(installed, available) ? undefined : { installed, available };
}

function newestTimerRun(body: unknown): Json | undefined {
  return list(body, 'runs').filter((run) => text(run, 'trigger') === 'timer').sort((a, b) => text(b, 'startedAt').localeCompare(text(a, 'startedAt')))[0];
}

/** Dry run, as the newest run of the timer recorded it; nothing when it was a real run or there was none. */
export function dryRunText(runsBody: unknown): string | undefined {
  const run = newestTimerRun(runsBody);
  if (!isJson(run) || run.dryRun !== true) {
    return undefined;
  }
  const bytes = num(run, 'wouldFreeBytes');
  const size = bytes === undefined ? '' : ` The last run would have freed ${sizeText(bytes)}.`;

  return `The newest timer run was a dry run: it cleaned nothing.${size} A new installation runs dry for its first 7 days. After that, only the setting keeps it dry; to turn it off, run in the distribution: wsl-care config set dryRun false`;
}

export function remindersOf(old: OldDaemon | undefined, dryRun: string | undefined): readonly Reminder[] {
  return [
    ...(old === undefined ? [] : [{ id: 'oldDaemon' as const, text: `Daemon ${old.installed} is installed, ${old.available} is available.` }]),
    ...(dryRun === undefined ? [] : [{ id: 'dryRun' as const, text: dryRun }]),
  ];
}
