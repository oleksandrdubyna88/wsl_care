/**
 * What a launch that ended with an error means. The suite writes `passed.json` as its very last step, so that file
 * says that EVERY scenario ran and passed. Seen in CI: after that the extension host ended with 0, and then VS Code's own
 * process crashed while it closed. Only that end is forgiven; any other code, and any end without the file, is a failure.
 */
import { existsSync } from 'node:fs';
import { join } from 'node:path';

/** 0xC0000005, a Windows access violation: native code crashed. Nothing in this extension is native. */
const ACCESS_VIOLATION = 3221225477;

export const PASSED_FILE = 'passed.json';

/** True when VS Code crashed only after the suite had passed. `folder` is the launch's own folder. */
export function crashedAfterPass(error, folder) {
  return error?.code === ACCESS_VIOLATION && existsSync(join(folder, PASSED_FILE));
}
