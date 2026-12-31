import type { Modal } from '../cleanup/modalText';
import type { Failure, ReadOutcome } from '../client/outcome';
import type { RunRead } from '../client/verbs';
import { callConfig, configOutcomeOf, type ConfigOutcome, type ConfigTarget, type SettingOp } from '../config/configCall';
import { failureText } from '../failureText';
import type { Runner } from '../process/runner';
import { callRoot, type RootOp } from '../root/rootCall';
import type { Numbers } from '../settings/numbers';
import type { DaemonLimits } from '../shared/daemonLimits';
import { DAY_MS, utcInstantOf } from '../shared/instants';
import { canWrite, configOutcome, type EffectiveConfig, type Entry } from './effectiveConfig';
import { AUTO_UPDATE, DRY_RUN, editOf, isLooser, resetAsks, ruleOf, sameValue, settingKeyOf, shapeOf, type KeyRule, type SettingKey, type SettingValue } from './keyRules';
import { labelOf } from './keyTexts';
import { lastCount, looserQuestion, shown, timerQuestion, updatesQuestion, type Next } from './questions';

/**
 * One change of one setting in this WSL: read what counts now, ask when the change lets more be removed, look again, write, and
 * read back. The page's own picture decides nothing: it can be hours old.
 */

export interface SettingsFlowDeps {
  readonly read: (request: RunRead) => Promise<ReadOutcome>;
  /** The validated, listed, running distribution, or why there is none. */
  readonly target: () => Promise<ConfigTarget | Failure>;
  /** Whether the page still shows the distribution that this change was made for. */
  readonly bound: () => boolean;
  readonly confirm: (modal: Modal) => Promise<boolean>;
  readonly runner: Runner;
  readonly numbers: () => Numbers;
  readonly limits: () => DaemonLimits;
  readonly wallNow: () => number;
}

/** What the person asked: a new value as the page spells it, or the reset. */
export interface Change {
  readonly key: string;
  readonly raw: string | undefined;
}

/**
 * `noted`: saved, and the daemon said something about it, such as another setting that it had to drop.
 * `unknown`: the write may have happened, so nothing more is changed before a new read. `readOnly`: this user may not write.
 * `config` is the newest configuration that was read, when there is one.
 */
export interface ChangeOutcome {
  readonly kind: 'saved' | 'noted' | 'nothing' | 'refused' | 'readOnly' | 'unknown';
  readonly sentence: string;
  readonly config?: EffectiveConfig;
}

const WEEK_DAYS = 7;
/** A setting that changes under each question ends the change instead of asking for ever. */
const MOST_QUESTIONS = 3;
const NOT_SAVED = 'Nothing was saved.';

type AutoUpdate = Extract<RootOp, { op: 'autoUpdate' }>;

interface Plan {
  readonly key: string;
  readonly rule: KeyRule;
  readonly next: Next;
  readonly op: SettingOp | AutoUpdate;
}

function planFor(key: SettingKey, rule: KeyRule, raw: string | undefined): Plan | string {
  if (raw === undefined) {
    return shapeOf(rule) !== 'none' ? { key, rule, next: 'reset', op: { op: 'resetKey', key } } : 'This setting is not changed here.';
  }
  const edit = editOf(rule, raw);

  return 'problem' in edit ? edit.problem : { key, rule, next: { value: edit.value }, op: { op: 'setKey', key, value: edit.text } };
}

/** Root's own setting has no reset: the daemon's verb knows on and off. */
function autoUpdatePlan(rule: KeyRule, raw = ''): Plan | string {
  const edit = editOf(rule, raw);

  return 'problem' in edit ? edit.problem : { key: AUTO_UPDATE, rule, next: { value: edit.value }, op: { op: 'autoUpdate', on: edit.value === true } };
}

function settingPlan({ key, raw }: Change): Plan | string {
  const [known, rule] = [settingKeyOf(key), ruleOf(key)];

  return known === undefined || rule === undefined ? 'This extension does not know the setting.' : planFor(known, rule, raw);
}

function planOf(change: Change): Plan | string {
  const rule = change.key === AUTO_UPDATE ? ruleOf(AUTO_UPDATE) : undefined;

  return rule === undefined ? settingPlan(change) : autoUpdatePlan(rule, change.raw);
}

function valueIn(config: EffectiveConfig, key: string): SettingValue {
  return config.entries.get(key)?.value ?? '';
}

function isNews({ next }: Plan, from: SettingValue): boolean {
  return next === 'reset' || !sameValue(from, next.value);
}

/** The current entry, or why the change can not be made on this configuration. */
function currentOf(config: EffectiveConfig, distro: string, plan: Plan): Entry | string {
  if (config.distro !== distro) {
    return 'The page shows another distribution.';
  }
  const entry = config.entries.get(plan.key);

  return entry === undefined || !canWrite(config) ? 'The daemon does not take this change now.' : entry;
}

function mustAsk({ rule, next, op }: Plan, from: SettingValue): boolean {
  if (op.op === 'autoUpdate') {
    return true;
  }

  return next === 'reset' ? resetAsks(rule) : isLooser(rule, from, next.value);
}

/** What a cleanup does hangs on several settings, so a yes counts only while every one of them is as it was at the question. */
function asked(config: EffectiveConfig): string {
  return [...config.entries].map(([key, { value }]) => `${key}=${String(value)}`).join('\n');
}

export class SettingsFlow {
  constructor(private readonly deps: SettingsFlowDeps) {}

  /** `distro` is the one whose settings the page shows. */
  async change(change: Change, distro: string): Promise<ChangeOutcome> {
    const plan = planOf(change);
    if (typeof plan === 'string') {
      return { kind: 'refused', sentence: `${plan} ${NOT_SAVED}` };
    }
    const fresh = await this.fresh(distro, plan);

    return 'kind' in fresh ? fresh : this.judged(plan, fresh, distro);
  }

  private async fresh(distro: string, plan: Plan): Promise<EffectiveConfig | ChangeOutcome> {
    const config = configOutcome(await this.deps.read({ read: 'configGet' }));
    if (typeof config === 'string') {
      return { kind: 'refused', sentence: `${config} ${NOT_SAVED}` };
    }
    const entry = currentOf(config, distro, plan);

    return typeof entry === 'string' ? { kind: 'refused', sentence: `${entry} ${NOT_SAVED}`, config } : config;
  }

  private judged(plan: Plan, config: EffectiveConfig, distro: string, questions = MOST_QUESTIONS): Promise<ChangeOutcome> {
    const from = valueIn(config, plan.key);
    if (!isNews(plan, from)) {
      return Promise.resolve({ kind: 'nothing', sentence: `${labelOf(plan.key)} already is ${shown(from)}.`, config });
    }

    return mustAsk(plan, from) ? this.askedFirst(plan, config, distro, questions) : this.write(plan, distro);
  }

  private async askedFirst(plan: Plan, config: EffectiveConfig, distro: string, questions: number): Promise<ChangeOutcome> {
    const answer = await this.answered(plan, config, distro);
    if ('kind' in answer) {
      return answer;
    }

    return asked(answer) === asked(config) ? this.write(plan, distro) : this.askedAgain(plan, answer, distro, questions);
  }

  private async askedAgain(plan: Plan, answer: EffectiveConfig, distro: string, questions: number): Promise<ChangeOutcome> {
    return questions > 1 ? this.judged(plan, answer, distro, questions - 1) : { kind: 'refused', sentence: `The setting changed under each question. ${NOT_SAVED}`, config: answer };
  }

  /** Asks once. After a yes: the configuration as it is then, which must be the one that the question named. */
  private async answered(plan: Plan, config: EffectiveConfig, distro: string): Promise<EffectiveConfig | ChangeOutcome> {
    return (await this.deps.confirm(await this.question(plan, config))) ? this.fresh(distro, plan) : { kind: 'nothing', sentence: NOT_SAVED, config };
  }

  private async question({ key, rule, next, op }: Plan, config: EffectiveConfig): Promise<Modal> {
    if (op.op === 'autoUpdate') {
      return updatesQuestion(config, op.on);
    }
    if (key !== DRY_RUN || next === 'reset') {
      return looserQuestion(rule, valueIn(config, key), next);
    }
    const now = this.deps.wallNow();
    const runs = await this.deps.read({ read: 'runs', from: utcInstantOf(now - WEEK_DAYS * DAY_MS), to: utcInstantOf(now) });

    return timerQuestion(config, lastCount(runs));
  }

  private async write(plan: Plan, distro: string): Promise<ChangeOutcome> {
    const target = await this.deps.target();
    if ('kind' in target) {
      return { kind: 'refused', sentence: `${failureText(target).sentence} ${NOT_SAVED}` };
    }
    if (target.distro !== distro || !this.deps.bound()) {
      return { kind: 'refused', sentence: `The page shows another machine now. ${NOT_SAVED}` };
    }

    return this.ended(plan, await this.call(plan.op, target), distro);
  }

  private async call(op: Plan['op'], target: ConfigTarget): Promise<ConfigOutcome> {
    const { runner, numbers, limits } = this.deps;
    if (op.op !== 'autoUpdate') {
      return callConfig(runner, target, op, numbers(), limits());
    }
    const result = await callRoot(runner, target, op, numbers(), limits());

    return result === undefined ? { kind: 'refused', messages: ['The call could not be built.'] } : configOutcomeOf(result, target.distro);
  }

  private async ended(plan: Plan, outcome: ConfigOutcome, distro: string): Promise<ChangeOutcome> {
    if (outcome.kind !== 'written') {
      return failedChange(outcome);
    }
    const config = await this.readBack(distro, plan);

    return config === undefined ? { kind: 'unknown', sentence: 'It is not known if the change was saved: the settings could not be read again.' } : savedOutcome(savedText(plan, config), outcome.notes, config);
  }

  private async readBack(distro: string, plan: Plan): Promise<EffectiveConfig | undefined> {
    const config = configOutcome(await this.deps.read({ read: 'configGet' }));

    return typeof config !== 'string' && config.distro === distro && config.entries.has(plan.key) ? config : undefined;
  }
}

function savedOutcome(sentence: string, notes: string, config: EffectiveConfig): ChangeOutcome {
  return notes === '' ? { kind: 'saved', sentence, config } : { kind: 'noted', sentence: `${sentence} The daemon says: ${notes}`, config };
}

/** Only these two endings say that nothing was written; after any other one the file may hold the new value. */
const NOT_WRITTEN: Partial<Record<Failure['kind'], ChangeOutcome['kind']>> = { refused: 'refused', notAsRoot: 'readOnly' };

function failedChange(failure: Failure): ChangeOutcome {
  const { sentence } = failureText(failure);
  const kind = NOT_WRITTEN[failure.kind];

  return kind === undefined ? { kind: 'unknown', sentence: `It is not known if the change was saved. ${sentence}` } : { kind, sentence: `${sentence} ${NOT_SAVED}` };
}

/** The value that counts now, which can be another than the saved one. */
function savedText(plan: Plan, config: EffectiveConfig): string {
  const { key, next } = plan;
  const value = valueIn(config, key);

  return next === 'reset' || !isNews(plan, value) ? `Saved: ${labelOf(key)} is ${shown(value)}.` : `Saved, but the daemon still uses ${shown(value)} for ${labelOf(key)}.`;
}
