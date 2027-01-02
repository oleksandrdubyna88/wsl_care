import assert from 'node:assert/strict';
import * as fs from 'node:fs';

import { parseAnswer, parseDaemonVersion } from '../../client/handshake';
import type { Failure, VerbOutcome } from '../../client/outcome';
import type { Verb } from '../../client/verbs';
import type { DistroList } from '../../wsl/distroTarget';
import { bodyOf, type Body } from './body';
import { golden, WINDOWS_STATUS } from './paths';

/**
 * Outcomes as the CLIENT produces them, for the view tests: a golden body (or an edited copy) read through the
 * client's own `parseAnswer`, so a view test sees exactly the typed answer the panel and the bar receive in the
 * product — never a hand-built object that could drift from the handshake.
 */

export type { Body };

/** A deep copy of one golden body, to edit. */
export function headBody(verb: 'status' | 'preview' | 'doctor', set = 'head'): Body {
  return structuredClone(golden(set, verb));
}

/** The Windows program's `status`, to edit: D: is critical in a sample of two minutes ago, and E: is an empty card reader. */
export function windowsBody(): Body {
  return bodyOf(JSON.parse(fs.readFileSync(WINDOWS_STATUS, 'utf8')), 'windows-status.json');
}

/** The client's answered outcome for `verb` over `body`. */
export function answered(verb: 'status' | 'preview' | 'doctor', body: Body, distro = 'Ubuntu'): VerbOutcome {
  const answer = parseAnswer(verb, JSON.stringify(body));
  if ('kind' in answer) {
    throw new Error(`the test body does not parse as ${verb}: ${JSON.stringify(answer)}`);
  }

  return { kind: 'answered', verb, distro, answer, daemonVersion: parseDaemonVersion('0.1.0') };
}

export type Entry = Record<string, unknown>;

/** `body` with its volumes read `age` seconds before the answer. D: is set to `level`, or to "not read". */
export function volumesRead(body: Body, age: number, level?: 'ok' | 'critical' | 'unread'): VerbOutcome {
  const verdict = (body.verdicts as Entry[]).find((v) => v.id === 'disk.volumeFree') ?? assert.fail();
  const d = ((body.disk as Entry).lettered as Entry[]).find((v) => v.letter === 'D') ?? assert.fail();
  verdict.basis = { ...(verdict.basis as Entry), ageSeconds: age };
  if (level === 'unread') {
    Object.assign(d, { level: 'unknown', judgedBy: 'not judged: its free space was not read', freeBytes: undefined, freePercent: undefined });
    Object.assign(verdict, { level: 'unknown', value: 'D: free not read — unknown; C: 400.0 GiB free (42.0 %) — ok' });
  } else if (level !== undefined) {
    d.level = level;
    Object.assign(verdict, { level, value: `D: 9.0 GiB free (5.0 %) — ${level}; C: 400.0 GiB free (42.0 %) — ok` });
  }

  return answered('status', body);
}

/** `body` with the commit charge of Windows at `level`, read `age` seconds before the answer. */
export function commitRead(body: Body, age: number, level: 'ok' | 'warn' | 'critical' | 'unknown'): VerbOutcome {
  const verdict = (body.verdicts as Entry[]).find((v) => v.id === 'host.commit') ?? assert.fail();
  const value = { ok: '50.0 of 80.0 GiB = 62.5 %', warn: '68.0 of 80.0 GiB = 85.0 %', critical: '76.0 of 80.0 GiB = 95.0 %', unknown: '' }[level];
  Object.assign(verdict, { level, value, basis: { ...(verdict.basis as Entry), ageSeconds: age } });

  return answered('status', body);
}

/** A failure outcome of `verb`. */
export function failed(verb: Verb, failure: Failure): VerbOutcome {
  return { ...failure, verb };
}

/** The three answered outcomes of one golden set, as a refreshed panel holds them. */
export function goldenOutcomes(set = 'head'): { status: VerbOutcome; preview: VerbOutcome; doctor: VerbOutcome } {
  return { status: answered('status', headBody('status', set)), preview: answered('preview', headBody('preview', set)), doctor: answered('doctor', headBody('doctor', set)) };
}

/** Sets `value` at a dotted path of `body` (every step before the last must exist). */
export function setAt(body: Body, path: string, value: unknown): Body {
  const keys = path.split('.');
  const key = keys.pop() ?? '';
  let parent: Record<string, unknown> = body;
  for (const step of keys) {
    parent = parent[step] as Record<string, unknown>;
  }
  parent[key] = value;

  return body;
}

/** A poller's `listDistros` for a test that lists nothing: WSL "failed", so a poller built without a list source drops nothing. */
export function NO_DISTRO_LIST(): Promise<DistroList | Failure> {
  return Promise.resolve({ kind: 'wslFailed', message: 'this test lists no distributions' });
}
