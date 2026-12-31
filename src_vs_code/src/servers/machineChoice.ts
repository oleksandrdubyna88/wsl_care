import type { DurableStore } from '../cleanup/journal';
import { machineKeyOf, serverKey, THIS_WSL, type MachineKey } from './machines';
import type { ServerState } from './serversHost';

/** Which machine the side panel and the Logs page show: one choice for both, kept over a reload. */

export const MACHINE_CHOICE_KEY = 'wslCare.machine.v1';

export interface MachineChoiceOptions {
  readonly durable: DurableStore;
  readonly servers: () => readonly ServerState[];
  readonly log: (line: string) => void;
}

export class MachineChoice {
  private chosen: MachineKey;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly options: MachineChoiceOptions) {
    this.chosen = machineKeyOf(options.durable.get(MACHINE_CHOICE_KEY)) ?? THIS_WSL;
  }

  /** The chosen server's state; `undefined` while this WSL is chosen, also because the chosen server left the setting. */
  server(): ServerState | undefined {
    return this.options.servers().find((state) => serverKey(state.alias) === this.chosen);
  }

  key(): MachineKey {
    return this.server() === undefined ? THIS_WSL : this.chosen;
  }

  choose(key: MachineKey): void {
    this.chosen = key;
    this.listeners.forEach((listener) => listener());
    Promise.resolve(this.options.durable.update(MACHINE_CHOICE_KEY, key)).catch((e: unknown) => { this.options.log(`the chosen machine was not kept: ${String(e)}`); });
  }

  /** The chosen server left the setting: this WSL is chosen, so the server does not take the pages back when its alias returns. */
  serversChanged(): void {
    if (this.chosen !== this.key()) {
      this.choose(THIS_WSL);
    }
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);

    return () => { this.listeners.delete(listener); };
  }
}
