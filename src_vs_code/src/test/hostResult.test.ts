import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import { createRequire } from 'node:module';
import * as os from 'node:os';
import * as path from 'node:path';

import { EXTENSION_ROOT } from './support/paths';
import { additional } from './support/suites';

interface HostResult {
  readonly PASSED_FILE: string;
  readonly crashedAfterPass: (error: unknown, folder: string) => boolean;
}

const { PASSED_FILE, crashedAfterPass } = createRequire(__filename)(path.join(EXTENSION_ROOT, 'scripts', 'host-result.mjs')) as HostResult;
const CRASH = { code: 3221225477 };

additional('only a crash of VS Code after all scenarios passed is forgiven', (t) => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'wsl-care-result-'));
  t.after(() => { fs.rmSync(folder, { recursive: true, force: true }); });

  assert.equal(crashedAfterPass(CRASH, folder), false, 'the suite did not reach its end');
  fs.writeFileSync(path.join(folder, PASSED_FILE), '{}');
  assert.equal(crashedAfterPass(CRASH, folder), true);
  assert.equal(crashedAfterPass({ code: 1 }, folder), false, 'another exit code');
  assert.equal(crashedAfterPass(new Error('did not finish within 600 s'), folder), false);
});
