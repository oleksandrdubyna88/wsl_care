import { versionAtLeast } from '../client/handshake';
import type { StatusAnswer } from '../client/outcome';
import { INSTALL_VERSION } from '../install/installCommand';
import { isJson, list, text, type Json } from '../panel/read';
import type { ViewLevel } from '../panel/view';
import { safeText } from '../panel/format';
import { THIS_WSL, type MachineKey } from '../servers/machines';
import type { SshRoute } from '../servers/sshRoute';
import type { MachineRow, MachinesView } from './machinesView';

/** The Machines page from what each machine answered. Pure. */

/** What `doctor` said, or why it did not answer. */
export type Checked = { readonly body: unknown } | { readonly reason: string };

export interface MachineFacts {
  readonly key: MachineKey;
  readonly name: string;
  /** This WSL, or a server of the setting. The others are only names in the SSH configuration, and nobody contacted them. */
  readonly known: boolean;
  /** `x.y.z` of a release, or what a build from source calls itself. */
  readonly version: string | undefined;
  readonly status: StatusAnswer | undefined;
  /** Why the newest `status` failed. */
  readonly failure: string | undefined;
  /** The name that has the daemon of this machine in its care, when this one is only another account there. A machine has ONE daemon. */
  readonly managedBy?: string | undefined;
  /** Equal for the names of one machine. */
  readonly machine: string;
}

export interface MachinesState {
  readonly checked: ReadonlyMap<MachineKey, Checked>;
  readonly checking: ReadonlySet<MachineKey>;
  /** The MACHINES with an installation that runs, not their names: a second one on the same machine would get in its way. */
  readonly installing: ReadonlySet<string>;
  readonly chosen: ReadonlySet<MachineKey>;
  readonly notice: readonly string[];
  readonly noticeLevel: ViewLevel;
}

export const NOTHING: MachinesState = { checked: new Map(), checking: new Set(), installing: new Set(), chosen: new Set(), notice: [], noticeLevel: 'none' };

const RELEASE = /^\d+\.\d+\.\d+$/;
const UPDATE_CAPABILITY = 'update.self';
const MOST_PROBLEMS = 3;

/** "0.8.0 → 0.9.0" of the daemon's own `daemon.update`. */
function verdictReleases({ status }: MachineFacts): readonly string[] {
  return (status?.verdicts ?? []).filter((verdict) => verdict.id === 'daemon.update')
    .map((verdict) => String(verdict.value).replace(/^.*→/, '').trim()).filter((version) => RELEASE.test(version));
}

/** The newest release that this extension or one of the machines knows of. */
export function newestOf(machines: readonly MachineFacts[]): string {
  return machines.flatMap(verdictReleases).reduce((best, one) => (versionAtLeast(best, one) ? best : one), INSTALL_VERSION);
}

export function updatesItself({ status }: MachineFacts): boolean {
  const capabilities = status?.body.capabilities;

  return Array.isArray(capabilities) && capabilities.includes(UPDATE_CAPABILITY);
}

/** What an installation leaves on the machine: its own update takes the newest release, the installer the one that is named here. */
export function targetOf(machine: MachineFacts, newest: string): string {
  return updatesItself(machine) ? newest : INSTALL_VERSION;
}

function isBehind(machine: MachineFacts, version: string, newest: string): boolean {
  return RELEASE.test(version) && !versionAtLeast(version, targetOf(machine, newest));
}

function versionLabel(machine: MachineFacts, version: string, newest: string): string {
  return isBehind(machine, version, newest) ? 'Update' : '';
}

/** A machine that did not answer may still have a daemon: the terminal can ask for the password that a read can not. */
function silentLabel({ known, failure }: MachineFacts): string {
  if (failure !== undefined) {
    return /is not installed/.test(failure) ? 'Install' : 'Install or update';
  }

  return known ? '' : 'Install';
}

function installLabel(machine: MachineFacts, newest: string): string {
  if (machine.managedBy !== undefined) {
    return '';
  }

  return machine.version === undefined ? silentLabel(machine) : versionLabel(machine, machine.version, newest);
}

type Words = Pick<MachineRow, 'works' | 'level'>;

function problems(body: unknown): readonly string[] {
  return list(body, 'checks').filter((check) => text(check, 'state') === 'problem').map((check) => text(check, 'detail', text(check, 'id')));
}

/** "20261231T133418Z-31: completed, 0.4 h ago" of `doctor`, without the id. */
function lastRun(body: Json): string {
  const said = list(body, 'checks').find((check) => text(check, 'id') === 'lastRun');
  const detail = said === undefined ? '' : text(said, 'detail', '').replace(/^\S+: /, '');

  return detail === '' ? 'yes' : `yes, last run ${detail}`;
}

function unhealthy(body: Json): string {
  const found = problems(body);
  const more = found.length > MOST_PROBLEMS ? `; and ${found.length - MOST_PROBLEMS} more` : '';

  return `no: ${found.length === 0 ? 'its own check says so' : `${found.slice(0, MOST_PROBLEMS).join('; ')}${more}`}`;
}

function judged(body: unknown): Words {
  if (!isJson(body)) {
    return { works: 'not known: the answer of its check can not be read', level: 'unknown' };
  }

  return body.healthy === true ? { works: safeText(lastRun(body)), level: 'ok' } : { works: safeText(unhealthy(body)), level: 'warn' };
}

function checkedWords(checked: Checked): Words {
  return 'body' in checked ? judged(checked.body) : { works: safeText(`not known: ${checked.reason}`), level: 'unknown' };
}

function managedWords({ managedBy }: MachineFacts): string | undefined {
  return managedBy === undefined ? undefined : safeText(`managed by ${managedBy}`);
}

function readWords(machine: MachineFacts): Words {
  if (machine.failure !== undefined) {
    return { works: safeText(machine.failure), level: 'unknown' };
  }

  return { works: machine.known ? 'not checked yet' : (managedWords(machine) ?? 'not contacted'), level: 'none' };
}

function wordsOf(machine: MachineFacts, state: MachinesState): Words {
  if (state.installing.has(machine.machine)) {
    return { works: 'installing, see its terminal', level: 'none' };
  }
  if (state.checking.has(machine.key)) {
    return { works: 'checking…', level: 'none' };
  }
  const checked = state.checked.get(machine.key);

  return checked === undefined ? readWords(machine) : checkedWords(checked);
}

function lastFailed(update: Json): string {
  const last = update.last;
  if (!isJson(last) || text(last, 'outcome') === 'installed') {
    return '';
  }

  return safeText(`, but ${text(last, 'to')} did not work: ${text(last, 'reason')}`);
}

function updateWords(update: Json): string {
  return `${update.automatic === true ? 'yes' : 'no, turned off there'}${lastFailed(update)}`;
}

function updatesText(machine: MachineFacts): string {
  if (machine.status === undefined) {
    return '';
  }
  const { update } = machine.status.body;

  return updatesItself(machine) && isJson(update) ? updateWords(update) : 'not yet: this version can not';
}

/** Only a machine that the extension reads anyway may be checked. */
function sourceOf(machine: MachineFacts, state: MachinesState): Pick<MachineRow, 'note' | 'check'> {
  const { key, known } = machine;

  return known ? { note: managedWords(machine) ?? '', check: !state.installing.has(machine.machine) && !state.checking.has(key) } : { note: 'from your SSH configuration', check: false };
}

function rowOf(machine: MachineFacts, state: MachinesState, newest: string): MachineRow {
  const { key, name, version = '' } = machine;
  const install = state.installing.has(machine.machine) ? '' : installLabel(machine, newest);

  return {
    key, known: machine.known, name: safeText(name), version: safeText(version), ...wordsOf(machine, state), ...sourceOf(machine, state),
    updates: updatesText(machine), install, chosen: install !== '' && state.chosen.has(key),
  };
}

export function buildMachinesView(machines: readonly MachineFacts[], state: MachinesState): MachinesView {
  const newest = newestOf(machines);
  const rows = machines.map((machine) => rowOf(machine, state, newest));

  return { newest, rows, installChosen: rows.some((row) => row.chosen), installAll: rows.some((row) => row.install !== ''), notice: state.notice.map((line) => safeText(line)), noticeLevel: state.noticeLevel };
}

interface Named {
  readonly facts: MachineFacts;
  readonly route: SshRoute;
}

/** This WSL, the servers of the setting, then the names of the SSH configuration that are not among them. */
export function withFound(known: readonly MachineFacts[], found: readonly { readonly key: MachineKey; readonly name: string }[], routes: ReadonlyMap<MachineKey, SshRoute>): readonly MachineFacts[] {
  const keys = new Set(known.map(({ key }) => key));
  const offered = found.filter(({ key }) => !keys.has(key)).map(({ key, name }): MachineFacts => ({ key, name, machine: key, known: false, version: undefined, status: undefined, failure: undefined }));
  // A name whose way is not known stands alone.
  const all = [...known, ...offered].map((facts): Named => ({ facts, route: routes.get(facts.key) ?? { machine: facts.key, root: false } }));
  const machines = new Set(all.map(({ route }) => route.machine));
  const shown = new Map([...machines].flatMap((machine) => ofOneMachine(machine, all.filter(({ route }) => route.machine === machine))));

  return all.map(({ facts }) => shown.get(facts.key) ?? facts);
}

/** `names` are all names of the machine. What one of them learned of the daemon holds for all. */
function ofOneMachine(machine: string, names: readonly Named[]): readonly (readonly [MachineKey, MachineFacts])[] {
  const answered = names.find(({ facts }) => facts.version !== undefined)?.facts;
  // Root's name, which runs the installer without `sudo`; without one, a name whose daemon answered.
  const manager = names.find(({ route }) => route.root)?.facts ?? answered;

  return names.map(({ facts }) => [facts.key, { ...withDaemon(facts, answered), machine, managedBy: manager?.key === facts.key ? undefined : manager?.name }]);
}

function withDaemon(own: MachineFacts, answered: MachineFacts | undefined): MachineFacts {
  return own.version === undefined && answered !== undefined ? { ...own, version: answered.version, status: answered.status } : own;
}

export function isWsl(key: MachineKey): boolean {
  return key === THIS_WSL;
}
