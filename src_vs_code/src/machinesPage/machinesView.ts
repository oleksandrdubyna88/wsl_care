import type { ViewLevel } from '../panel/view';
import type { MachineKey } from '../servers/machines';

/** What the host posts to the Machines page (`media/machinesPage.js`): plain strings, booleans and arrays. */

export interface MachineRow {
  readonly key: MachineKey;
  readonly name: string;
  /** Where the name comes from, for a server that is not in the setting; who manages the daemon there; else `''`. */
  readonly note: string;
  /** The extension reads it anyway, so it has a *Check*. */
  readonly known: boolean;
  readonly version: string;
  /** Whether its daemon works, in words. */
  readonly works: string;
  readonly level: ViewLevel;
  /** Whether it updates itself, in words. */
  readonly updates: string;
  /** *Install* or *Update*; `''` when there is nothing to install. */
  readonly install: string;
  /** *Check* may be pressed. */
  readonly check: boolean;
  /** Chosen for *Install or update the chosen ones*. */
  readonly chosen: boolean;
}

export interface MachinesView {
  readonly newest: string;
  readonly rows: readonly MachineRow[];
  readonly installChosen: boolean;
  /** At least one machine has something to install. */
  readonly installAll: boolean;
  /** How the last installation or addition ended, one line each. */
  readonly notice: readonly string[];
  readonly noticeLevel: ViewLevel;
}
