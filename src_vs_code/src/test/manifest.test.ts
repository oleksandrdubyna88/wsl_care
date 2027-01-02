import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import { EXTENSION_ROOT } from './support/paths';
import { NUMBER_NAMES, NUMBER_SETTINGS } from '../settings/numbers';
import { critical } from './support/suites';

/**
 * What VS Code reads from `package.json` decides what a workspace may steer; no compiler checks it.
 */

interface Manifest {
  readonly contributes: { readonly configuration: { readonly properties: Readonly<Record<string, { readonly scope?: string }>> } };
}

const manifest = JSON.parse(fs.readFileSync(path.join(EXTENSION_ROOT, 'package.json'), 'utf8')) as Manifest;
const settings = manifest.contributes.configuration.properties;

critical('every wslCare setting is application-scoped — a cloned repository\'s .vscode/settings.json cannot steer it', () => {
  const names = Object.keys(settings);
  assert.deepEqual(names.sort(), ['wslCare.distro', 'wslCare.helpLanguage', 'wslCare.notifications', 'wslCare.refreshSeconds', 'wslCare.sshHosts', 'wslCare.windowsTime.setAutomaticStart', ...NUMBER_NAMES.map((name) => `wslCare.${NUMBER_SETTINGS[name].key}`)].sort(), 'the two E5 settings, the servers, the Windows Time fix switch (PLAN_windows_time_guard.md D7) and the number table (numbers.test.ts)');
  for (const name of names) {
    assert.equal(settings[name]?.scope, 'application', name);
  }
});
