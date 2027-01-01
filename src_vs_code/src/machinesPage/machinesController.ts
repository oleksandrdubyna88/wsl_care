import type { VerbOutcome } from '../client/outcome';
import { failureText } from '../failureText';
import { installOn, type InstallDeps, type InstallEnd, type InstallMachine } from '../install/installFlow';
import type { MachineKey } from '../servers/machines';
import { parseMachinesMessage, type MachinesMessage } from './machinesMessages';
import type { MachinesView } from './machinesView';
import { buildMachinesView, isWsl, newestOf, NOTHING, targetOf, type Checked, type MachineFacts, type MachinesState } from './machinesViewModel';

/**
 * The host side of the Machines page. Opening it checks the machines that the extension reads anyway: this WSL and the servers of the
 * setting. A name that is only in the SSH configuration is contacted by *Install*, after a question, and by nothing else.
 * One installation for each machine at a time; the page names a machine by its key, and a key that it does not show starts nothing.
 */

export interface Target extends InstallMachine {
  readonly key: MachineKey;
}

export interface MachinesControllerOptions extends InstallDeps<Target> {
  readonly machines: () => readonly MachineFacts[];
  /** Looks again which names the SSH configuration has; it contacts nobody. */
  readonly look: () => Promise<void>;
  /** `doctor` of one machine; it changes nothing there. */
  readonly doctor: (key: MachineKey) => Promise<VerbOutcome>;
  /** Asks for a server's name and puts it into the setting: the reason when it could not, `undefined` when it did or the person stopped. */
  readonly addServer: () => Promise<string | undefined>;
  readonly post: (view: MachinesView) => void;
}

type Handlers = { readonly [K in MachinesMessage['type']]: (message: Extract<MachinesMessage, { readonly type: K }>) => Promise<void> | void };

function including<T>(set: ReadonlySet<T>, items: readonly T[]): ReadonlySet<T> {
  return new Set([...set, ...items]);
}

function without<T>(set: ReadonlySet<T>, items: readonly T[]): ReadonlySet<T> {
  return new Set([...set].filter((item) => !items.includes(item)));
}

/** Two installations at a time on one machine would get in each other's way. */
function onePerMachine(machines: readonly MachineFacts[], may: ReadonlySet<MachineKey>, installing: ReadonlySet<MachineKey>): readonly MachineFacts[] {
  const taken = machines.filter(({ key }) => installing.has(key));
  const free = machines.filter(({ key, machine }) => may.has(key) && !taken.some((one) => one.machine === machine));

  return free.filter((one, i) => free.findIndex(({ machine }) => machine === one.machine) === i);
}

function checkedOf(outcome: VerbOutcome): Checked {
  return outcome.kind === 'answered' ? { body: 'body' in outcome.answer ? outcome.answer.body : undefined } : { reason: failureText(outcome).sentence };
}

export class MachinesController {
  private state: MachinesState = NOTHING;
  private readonly handlers: Handlers = {
    ready: () => this.checkAll(),
    checkAll: () => this.checkAll(),
    check: ({ key }) => this.check([key]),
    choose: ({ key }) => { this.choose(key); },
    install: ({ key }) => this.install([key]),
    installAll: () => this.install(this.options.machines().map(({ key }) => key)),
    installChosen: () => this.install([...this.state.chosen]),
    add: () => this.add(),
  };

  constructor(private readonly options: MachinesControllerOptions) {}

  view(): MachinesView {
    return buildMachinesView(this.options.machines(), this.state);
  }

  async receive(raw: unknown): Promise<void> {
    const message = parseMachinesMessage(raw);
    if (message !== undefined) {
      await (this.handlers[message.type] as (message: MachinesMessage) => Promise<void> | void)(message);
    }
  }

  /** A machine was read, or the list of them changed. */
  changed(): void {
    this.options.post(this.view());
  }

  async checkAll(): Promise<void> {
    await this.options.look();
    await this.check(this.options.machines().map(({ key }) => key));
  }

  private put(change: Partial<MachinesState>): void {
    this.state = { ...this.state, ...change };
    this.changed();
  }

  private async check(keys: readonly MachineKey[]): Promise<void> {
    const may = new Set(this.view().rows.filter((row) => row.check).map((row) => row.key));
    const asked = keys.filter((key) => may.has(key));
    this.put({ checking: including(this.state.checking, asked) });
    await Promise.all(asked.map(async (key) => {
      const checked = checkedOf(await this.options.doctor(key));
      this.put({ checking: without(this.state.checking, [key]), checked: new Map([...this.state.checked, [key, checked]]) });
    }));
  }

  private choose(key: MachineKey): void {
    this.put({ chosen: this.state.chosen.has(key) ? without(this.state.chosen, [key]) : including(this.state.chosen, [key]) });
  }

  private targets(keys: readonly MachineKey[]): readonly Target[] {
    const machines = this.options.machines();
    const may = new Set(this.view().rows.filter((row) => row.install !== '' && keys.includes(row.key)).map((row) => row.key));
    const newest = newestOf(machines);

    return onePerMachine(machines, may, this.state.installing).map((machine) => ({
      key: machine.key, name: machine.name, wsl: isWsl(machine.key), version: machine.version, target: targetOf(machine, newest), added: !machine.known,
    }));
  }

  private async install(keys: readonly MachineKey[]): Promise<void> {
    const targets = this.targets(keys);
    if (targets.length === 0) {
      return;
    }
    const taken = targets.map(({ key }) => key);
    // Taken before the question: a second click while it is open asks nothing.
    this.put({ installing: including(this.state.installing, taken), notice: [], noticeLevel: 'none' });
    const ends = await installOn(this.options, targets).catch((error: unknown) => { this.release(taken); throw error; });
    if (ends === undefined) {
      this.release(taken);
      return;
    }
    this.put({ chosen: without(this.state.chosen, taken) });
    await Promise.all([...ends].map(async ([{ key }, end]) => {
      this.told(await end);
      this.release([key]);
      await this.check([key]);
    }));
  }

  private release(keys: readonly MachineKey[]): void {
    this.put({ installing: without(this.state.installing, keys) });
  }

  private told({ good, line }: InstallEnd): void {
    this.put({ notice: [...this.state.notice, line], noticeLevel: good && this.state.noticeLevel !== 'warn' ? 'ok' : 'warn' });
  }

  private async add(): Promise<void> {
    const problem = await this.options.addServer();
    this.put(problem === undefined ? { notice: [], noticeLevel: 'none' } : { notice: [problem], noticeLevel: 'warn' });
  }
}
