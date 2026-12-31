import assert from 'node:assert/strict';

import { DAEMON_EXIT } from '../client/exitCodes';
import { classifyExit, notInstalledSignature } from '../client/failures';
import { missingBinaryStderr } from './fake/fakeWsl';
import { critical } from './support/suites';

/**
 * "Not installed" is read ONLY from the measured signature, for exactly our path: a missing binary exits 1, which is
 * also the daemon's own `RunFailed`.
 */

const DAEMON = '/opt/wsl-care/bin/wsl-care';
const none = Buffer.alloc(0);
const utf8 = (s: string): Buffer => Buffer.from(s, 'utf8');

/** The measured stderr of 2026-10-03, byte for byte but the relay pid. */
const MEASURED_MISSING = '<3>WSL (190724 - Relay) ERROR: CreateProcessCommon:818: execvpe(/opt/wsl-care/bin/wsl-care) failed: No such file or directory\n';

critical('the measured missing-binary signature, and only for our path at exit 1, is "not installed"', () => {
  assert.equal(missingBinaryStderr(190724), MEASURED_MISSING, 'the fake writes the measured line');
  assert.match(MEASURED_MISSING.trimEnd(), notInstalledSignature(DAEMON));
  assert.deepEqual(classifyExit(DAEMON_EXIT.runFailed, none, utf8(MEASURED_MISSING), 'Ubuntu', DAEMON), { kind: 'notInstalled', distro: 'Ubuntu' });
});
