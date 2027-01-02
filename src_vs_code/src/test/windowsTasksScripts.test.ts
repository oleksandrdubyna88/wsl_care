import assert from 'node:assert/strict';

import { TASK_NAMES } from '../client/verbs';
import { registerTaskScript, removeTasksScript as peerRemove, terminatesHereString } from '../scheduler/registerScript';
import { installTaskScript, removeTasksScript, runNowScript } from '../windowsTasks/tasksScripts';
import { runTaskScript } from '../scheduler/runScript';
import { additional, critical } from './support/suites';
import { renderAnswer } from './support/windowsTasks';

/**
 * The scripts of the Windows tasks: a foreign name cannot reach one, and the removal can never touch the guard.
 * Nothing here starts a PowerShell.
 */

const XML = String(renderAnswer('watch from the staged copy').xml);

critical('a foreign task name or folder throws RangeError; a terminator line throws RangeError; the closed list is checked at runtime', () => {
  assert.throws(() => installTaskScript('other' as never, XML), RangeError);
  assert.throws(() => installTaskScript('windows-time-guard' as never, XML), RangeError, 'the guard\'s name is not one of the two tasks');
  assert.throws(() => registerTaskScript('wsl-care', "x'; Remove-Item -Recurse /", XML), RangeError);
  assert.throws(() => registerTaskScript("wsl-care'; evil", 'watch', XML), RangeError);
  assert.throws(() => registerTaskScript('wsl-care', 'watch', `${XML}\n'@\nRemove-Item x`), RangeError);
  assert.equal(terminatesHereString(`${XML}\r\n'@`), true);
  assert.equal(terminatesHereString("a '@ b"), false);
});

critical('the removal deletes the two tasks, never names the guard, HKLM or a service, and deletes the folder only when nothing else is in it', () => {
  const script = removeTasksScript();
  assert.match(script, /\$folder\.DeleteTask\('watch', 0\)/);
  assert.match(script, /\$folder\.DeleteTask\('archive', 0\)/);
  assert.doesNotMatch(script, /windows-time-guard|HKLM|-Service|w32tm|Remove-Item|Test-Path/);
  assert.match(script, /GetTasks\(1\)\)\.Count -eq 0 -and @\(\$folder\.GetFolders\(0\)\)\.Count -eq 0\) \{ \$service\.GetFolder\('\\'\)\.DeleteFolder\('wsl-care', 0\)/, 'the remove deleted the folder with a task in it');
  assert.equal(script.split('DeleteFolder(').length, 2, 'ONE folder delete');
  assert.ok(script.indexOf("DeleteTask('archive'") < script.indexOf('DeleteFolder('), 'the folder goes after the tasks');
  assert.match(script, /exit 31/);
  assert.match(script, /exit 32/);
  assert.equal(script, peerRemove('wsl-care', TASK_NAMES));
});

/** `needle` is in the script AND comes before the start — an ABSENT line (index -1) would pass a bare `<`, so presence is asserted first. */
function precedesRun(text: string, needle: string, why: string): void {
  const at = text.indexOf(needle);
  assert.notEqual(at, -1, 'the script has no ' + needle);
  assert.ok(at < text.indexOf('.Run('), why);
}

additional('the run-now script names ONE folder and ONE task, reads the state before Run, and refuses a foreign name', () => {
  for (const task of TASK_NAMES) {
    const text = runNowScript(task);
    assert.equal(text.split("GetFolder('\\wsl-care')").length, 2, 'ONE folder');
    assert.equal(text.split("GetTask('" + task + "')").length, 2, 'ONE task');
    assert.equal(text.split('.Run(').length, 2, 'ONE start');
    assert.ok(text.startsWith('$env:PSModulePath'), 'the module path is pinned first');
    precedesRun(text, "'state='", 'the state is read AFTER Run(');
    precedesRun(text, '-eq 4 -or $task.LastTaskResult -eq 267009', 'the running test comes AFTER Run(');
    precedesRun(text, 'if (-not $enabled) { exit ', 'the disabled test comes AFTER Run(');
    const enabled = text.split(String.fromCharCode(10)).find((line) => line.startsWith('$enabled = $false; try {')) ?? '';
    assert.match(enabled, /\$enabled = \[bool\]\$task\.Enabled \} catch \{.*exit 37 \}/, 'a task whose switch cannot be read is refused, never started');
    precedesRun(text, '$task.Definition.Principal', 'the principal is read AFTER Run(');
    precedesRun(text, 'WindowsIdentity]::GetCurrent().User.Value', 'the reader SID is read AFTER Run(');
    precedesRun(text, '[int]$p.LogonType -eq 3', 'the logon type is compared AFTER Run(');
    precedesRun(text, '[int]$p.RunLevel -eq 0', 'the run level is compared AFTER Run(');
    precedesRun(text, '$ok = $false', 'the verdict does not start refused AFTER Run(');
    precedesRun(text, 'if (-not $ok) { exit 38 }', 'the principal refusal comes AFTER Run(');
    precedesRun(text, '$running = $true', 'the running verdict does not start refused AFTER Run(');
    precedesRun(text, 'if ($running) { exit 35 }', 'the running refusal comes AFTER Run(');
    assert.ok(text.indexOf('$ok = $false') < text.indexOf('$ok = ($sid -eq'), 'the verdict starts refused BEFORE the compare');
    const guard = text.split(String.fromCharCode(10)).find((line) => line.startsWith('$ok = $false; try {')) ?? '';
    assert.ok(guard.includes('$ok = ($sid -eq') && guard.endsWith('catch { $ok = $false }'), 'the compare sits INSIDE a try whose catch refuses');
    const state = text.split(String.fromCharCode(10)).find((line) => line.startsWith('$running = $true; try {')) ?? '';
    assert.ok(state.includes('$running = (') && state.includes('catch {') && state.includes('exit 37'), 'a state that cannot be read is exit 37, never a fall through to Run');
    assert.match(text, /\.Run\(\$null\)/);
    for (const code of [34, 35, 36, 37, 38]) {
      assert.ok(text.includes('exit ' + code), 'exit ' + code);
    }
    assert.doesNotMatch(text, /windows-time-guard|HKLM|-Service|w32tm|Remove-Item|Register-ScheduledTask|DeleteTask|RunEx|schtasks|Import-Module/);
    assert.doesNotMatch(text, /--timer|\bact\b|wsl-care\.exe|\btasks\b/, 'no daemon word');
  }
  assert.throws(() => runNowScript('other' as never), RangeError);
  assert.throws(() => runNowScript('windows-time-guard' as never), RangeError, 'the guard\'s name is not one of the two tasks');
  assert.throws(() => runTaskScript("wsl-care'; evil", 'watch'), RangeError);
  assert.throws(() => runTaskScript('wsl-care', "x'; Remove-Item /"), RangeError);
});
