import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import * as path from 'node:path';

import { EXTENSION_ROOT } from './support/paths';
import { additional } from './support/suites';

type Options = { readonly maxRetries: number; readonly retryDelay: number };
type RemoveFolder = (folder: string, seams: { remove: (folder: string, options: Options) => void; say: (line: string) => void }) => boolean;

const { removeFolder } = createRequire(__filename)(path.join(EXTENSION_ROOT, 'scripts', 'remove-folder.mjs')) as { removeFolder: RemoveFolder };

additional('a temporary folder that another program still holds is tried again, then named, and never fails the run', () => {
  const said: string[] = [];
  const waits: Options[] = [];
  const gone = removeFolder('run-1', {
    remove: (_folder, options) => {
      waits.push(options);
      throw new Error('EBUSY: resource busy or locked');
    },
    say: (line) => said.push(line),
  });

  assert.equal(gone, false);
  assert.ok(waits[0].maxRetries > 0 && waits[0].retryDelay > 0);
  assert.deepEqual(said, ['the temporary folder run-1 stays: EBUSY: resource busy or locked']);
});
