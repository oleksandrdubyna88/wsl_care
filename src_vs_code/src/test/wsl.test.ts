import assert from 'node:assert/strict';

import { parseDefaultDistro } from '../wsl/distros';
import { wslExecutable } from '../wsl/wslExecutable';
import { verboseTable } from './support/recordingRunner';
import { critical } from './support/suites';

/**
 * What `wsl.exe` says, over MEASURED fixtures (2026-10-03, WSL 2.7.10.0).
 */

critical('without a drive-absolute SystemRoot there is no launcher — no fallback to a name, a UNC share or PATH', () => {
  for (const env of [{}, { SystemRoot: '' }, { SystemRoot: 'Windows' }, { SystemRoot: '\\\\server\\share\\Windows' }, { SystemRoot: '/mnt/c/Windows' }, { PATH: 'C:\\Windows\\System32' }]) {
    assert.equal(wslExecutable(env), undefined, JSON.stringify(env));
  }
});

critical('the default is the one row -l -v marks with * — measured layout; header words are localised, the marker is not', () => {
  const measured = '  NAME              STATE           VERSION\r\n* Ubuntu            Running         2\r\n  docker-desktop    Running         2\r\n  Ubuntu-26.04      Running         2\r\n';
  assert.equal(verboseTable([{ name: 'Ubuntu', running: true }, { name: 'docker-desktop', running: true }, { name: 'Ubuntu-26.04', running: true }], 'Ubuntu'), measured, 'the test table is the measured one');
  assert.equal(parseDefaultDistro(measured), 'Ubuntu');
  const localised = '  NAME              ZUSTAND         VERSION\r\n  Ubuntu            Wird ausgeführt 2\r\n* Debian            Beendet         2\r\n';
  assert.equal(parseDefaultDistro(localised), 'Debian');
});
