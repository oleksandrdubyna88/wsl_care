/**
 * Removes a temporary folder of a test run, and never decides the result of that run. On Windows an editor that has
 * ended can still hold a file for a moment (its crash reporter did, in CI), and a throw here would also hide the real
 * error of a scenario that failed. So the removal is tried again for some seconds, and a folder that stays is only said.
 */
import { rmSync } from 'node:fs';

/** Node waits 200 ms longer after each try: about 11 s in all. */
const RETRIES = { maxRetries: 10, retryDelay: 200 };

/** True when the folder is gone. `remove` and `say` are replaced by the test. */
export function removeFolder(folder, { remove = rmSync, say = console.warn } = {}) {
  try {
    remove(folder, { recursive: true, force: true, ...RETRIES });
    return true;
  } catch (error) {
    say(`the temporary folder ${folder} stays: ${error.message}`);
    return false;
  }
}
