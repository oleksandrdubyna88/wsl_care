import assert from 'node:assert/strict';

import { engineOf, type PwshFacts } from '../powershell/elevatedEngine';
import { critical } from './support/suites';

/**
 * The ONE resolver of the elevated PowerShell trusts only the Program Files the read itself named.
 */

const PROGRAM_FILES = 'C:\\Program Files';

critical('R1: a ProgramFiles pointed at a user folder, with a "signed" package path planted under it, elevates nothing — 5.1 runs', () => {
  const evil = 'C:\\Users\\user\\Evil';
  const planted = `${evil}\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe`;
  const facts: PwshFacts = { store: { kind: 'signed', path: planted }, msi: undefined, programFiles: PROGRAM_FILES };
  const env = { SystemRoot: 'C:\\Windows', ProgramFiles: evil };
  assert.equal(engineOf(env, () => undefined, facts).kind, 'windows', 'the read named the real Program Files; the environment differs');
});
