import assert from 'node:assert/strict';

import type { Failure } from '../client/outcome';
import { type TerminalTarget } from '../client/WslCareClient';
import { INSTALL_COMMAND } from '../install/installCommand';
import { installDaemon, type InstallDeps, type InstallPrompt, type TerminalSpec } from '../install/installDaemon';
import { critical } from './support/suites';

/**
 * *Install daemon*: the command is pinned and attested, and it is TYPED into a terminal (`sendText(…, false)`), never
 * executed.
 */

const WSL = 'C:\\Windows\\System32\\wsl.exe';

interface Recorded {
  readonly events: string[];
  readonly prompts: InstallPrompt[];
  readonly terminals: TerminalSpec[];
  readonly typed: { text: string; addNewLine: boolean }[];
  readonly reports: string[];
}

function deps(target: () => Promise<TerminalTarget | Failure>, answer: boolean): { deps: InstallDeps; seen: Recorded } {
  const seen: Recorded = { events: [], prompts: [], terminals: [], typed: [], reports: [] };
  return {
    seen,
    deps: {
      target: async () => {
        seen.events.push('target');
        return target();
      },
      confirm: (prompt) => {
        seen.events.push('confirm');
        seen.prompts.push(prompt);
        return Promise.resolve(answer);
      },
      openTerminal: (spec) => {
        seen.events.push('openTerminal');
        seen.terminals.push(spec);
        return {
          show: () => { seen.events.push('show'); },
          sendText: (text, addNewLine) => {
            seen.events.push('sendText');
            seen.typed.push({ text, addNewLine });
          },
        };
      },
      report: (message) => { seen.reports.push(message); },
    },
  };
}

const UBUNTU: TerminalTarget = { kind: 'terminal', shellPath: WSL, shellArgs: ['-d', 'Ubuntu', '--cd', '~'], distro: 'Ubuntu' };

critical('the command never skips the attestation, never fetches from main, and carries no shell trick beyond the one pipe', () => {
  assert.equal(INSTALL_COMMAND.includes('--skip-attestation'), false);
  assert.equal(INSTALL_COMMAND.includes('/main/'), false);
  assert.equal(INSTALL_COMMAND.split('|').length, 2, 'exactly one pipe');
  const fixed = INSTALL_COMMAND.replace(/ --distro-name "\$WSL_DISTRO_NAME"$/, '');
  assert.notEqual(fixed, INSTALL_COMMAND, 'the one variable is the quoted name WSL sets');
  assert.equal(/[;&`$<>\n\r]/.test(fixed), false, 'no ;, &, backtick, other $, redirection or newline');
});

critical('confirmed: the distribution is resolved first, then the modal, then ONE terminal in it — and the command is typed, NOT executed', async () => {
  const { deps: d, seen } = deps(() => Promise.resolve(UBUNTU), true);
  assert.deepEqual(await installDaemon(d), { kind: 'typed', distro: 'Ubuntu' });
  assert.deepEqual(seen.events, ['target', 'confirm', 'openTerminal', 'show', 'sendText']);
  assert.deepEqual(seen.terminals, [{ name: 'AI OS Care — install (Ubuntu)', shellPath: WSL, shellArgs: ['-d', 'Ubuntu', '--cd', '~'] }]);
  assert.deepEqual(seen.typed, [{ text: INSTALL_COMMAND, addNewLine: false }], 'sendText(command, false): typed, never run');
});
