import assert from 'node:assert/strict';
import * as childProcess from 'node:child_process';
import * as fs from 'node:fs';
import * as os from 'node:os';
import * as path from 'node:path';

import type { ProcessRequest } from '../process/runner';
import { NOT_FOUND_HRESULT, queryRequest } from '../scheduler/queryScript';
import { schedulerReadOf } from '../scheduler/schedulerAnswer';
import { installScript, QUERY_SCRIPT, REMOVE_SCRIPT } from '../windowsTime/guardScripts';
import { GUARD_SDDL, guardArguments, guardScript, guardTaskXml, MODULES, START_ALLOWED_FUNCTION, START_TYPE_QUERY, STAMP_KEY, STOP_QUERY, TASK_POWERSHELL, type GuardOptions } from '../windowsTime/guardTask';
import { guardStateFromRead } from '../windowsTime/guardState';
import { BODY, SET_AUTOMATIC } from '../windowsTime/windowsTimeFix';
import { commandAfterArgv } from './support/commandLine';
import { MUTATING } from './support/noRealWsl';
import { additional, critical } from './support/suites';
import { at, parseXml, type XmlElement } from './support/xmlTree';

/**
 * The Windows Time guard's task and scripts, read back PARSED. On the Windows leg PowerShell's own parser reads them;
 * nothing is ever registered, and only read-only pieces run.
 */

const DEFAULTS: GuardOptions = { setAutomaticStart: true, everyHours: 4, minMinutesBetweenStarts: 10, delaySeconds: 60, timeLimitMinutes: 5 };
const OTHER: GuardOptions = { setAutomaticStart: false, everyHours: 7, minMinutesBetweenStarts: 3, delaySeconds: 0, timeLimitMinutes: 9 };
const LARGEST: GuardOptions = { setAutomaticStart: true, everyHours: 168, minMinutesBetweenStarts: 1440, delaySeconds: 3600, timeLimitMinutes: 60 };
const ENV = { SystemRoot: 'C:\\Windows' } as const;
const POWERSHELL = 'C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe';

function task(options: GuardOptions): XmlElement {
  return parseXml(guardTaskXml(options));
}

critical('the action is ONE line that survives the command line byte for byte: no double quote, tab, newline, double space or %', () => {
  for (const options of [DEFAULTS, OTHER, LARGEST]) {
    const script = guardScript(options);
    assert.doesNotMatch(script, /["\t\r\n%]| {2}/, 'CommandLineToArgvW would change it, or Task Scheduler would expand it');
    assert.equal(commandAfterArgv(guardArguments(options)), script);
  }
  assert.equal(commandAfterArgv('-NoProfile -Command a  b'), 'a b', 'the round trip does collapse a double space — which is why the script may hold none');
});

critical('the action does only what the owner listed, in the order that makes it safe', () => {
  const script = guardScript(DEFAULTS);
  const order = [
    MODULES,
    'if ($null -eq $service) { exit 22 }',
    SET_AUTOMATIC,
    "if ($service.Status -ne 'Running') {",
    'Set-ItemProperty -Path $key -Name lastStartUtcTicks',
    BODY.join('; '),
  ].map((part) => script.indexOf(part));
  assert.ok(order.every((i) => i >= 0), `every part present: ${JSON.stringify(order)}`);
  assert.deepEqual([...order].sort((a, b) => a - b), order, 'modules → the service exists → start type FIRST (a Disabled service is set Automatic even when rate-limited) → the rate limit → the stamp written BEFORE the start → story 1\'s start and resync');
  assert.ok(script.endsWith(BODY.join('; ')), 'story 1\'s lines verbatim, last');
  assert.ok(script.startsWith(`${MODULES}; `));
  assert.ok(script.includes(`$key = '${STAMP_KEY}'`) && STAMP_KEY.startsWith('HKLM:\\SOFTWARE\\'), 'the stamp under HKLM\\SOFTWARE — only administrators and SYSTEM write there');
});

critical('the start-type line runs only when the start type is not already Automatic — so the guard\'s own change cannot re-fire its 7040 trigger', () => {
  const script = guardScript(DEFAULTS);
  const guarded = `if ($service.StartType -ne 'Automatic') { ${SET_AUTOMATIC} }`;
  assert.ok(script.includes(guarded), 'a Set-Service on every run could write a 7040 every run and re-trigger the task every delaySeconds');
  assert.equal(script.split(SET_AUTOMATIC).length - 1, 1, 'SET_AUTOMATIC appears once, and only inside the condition');
});

critical('own code review k2: every guard script FIRST pins the module path, with no command — nothing is looked up in a user-writable module folder before it', () => {
  assert.equal(MODULES, "$env:PSModulePath = $PSHOME + '\\Modules'", 'an assignment of two values: no cmdlet to autoload');
  for (const script of [guardScript(DEFAULTS), installScript(DEFAULTS), REMOVE_SCRIPT, QUERY_SCRIPT]) {
    assert.ok(script.startsWith(MODULES), script.slice(0, 60));
  }
});

/** The triggers that carry `delaySeconds` — every one but the periodic one — in document order. */
function delayedTriggers(root: XmlElement): readonly XmlElement[] {
  return at(root, 'Triggers').children.filter((t) => t.name !== 'TimeTrigger');
}

function eventSubscriptions(root: XmlElement): readonly string[] {
  return at(root, 'Triggers').children.filter((t) => t.name === 'EventTrigger').map((t) => at(t, 'Subscription').text);
}

critical('the definition: SYSTEM, its descriptor, five triggers, one at a time, and the fixed action — read back PARSED', () => {
  const root = task(DEFAULTS);
  assert.equal(root.name, 'Task');
  assert.equal(root.attributes.xmlns, 'http://schemas.microsoft.com/windows/2004/02/mit/task');
  assert.equal(at(root, 'Principals', 'Principal', 'UserId').text, 'S-1-5-18');
  assert.equal(at(root, 'Principals', 'Principal', 'RunLevel').text, 'HighestAvailable');
  assert.equal(at(root, 'RegistrationInfo', 'SecurityDescriptor').text, GUARD_SDDL);
  assert.deepEqual(at(root, 'Triggers').children.map((t) => t.name), ['BootTrigger', 'LogonTrigger', 'TimeTrigger', 'EventTrigger', 'EventTrigger']);
  assert.equal(delayedTriggers(root).length, 4);
  for (const trigger of delayedTriggers(root)) {
    assert.equal(at(trigger, 'Delay').text, 'PT60S', trigger.name);
    assert.equal(at(trigger, 'Enabled').text, 'true', trigger.name);
  }
  assert.equal(at(root, 'Triggers', 'TimeTrigger', 'Repetition', 'Interval').text, 'PT4H');
  assert.deepEqual(eventSubscriptions(root), [STOP_QUERY, START_TYPE_QUERY], 'the stop event first, the start-type change second');
  assert.match(STOP_QUERY, /Path="Microsoft-Windows-Time-Service\/Operational".*Provider\[@Name='Microsoft-Windows-Time-Service'\] and EventID=258\]/, 'research T8: the measured QueryList — event 258, not 7036');
  assert.equal(START_TYPE_QUERY, `<QueryList><Query Id="0" Path="System"><Select Path="System">*[System[Provider[@Name='Service Control Manager'] and EventID=7040] and EventData[Data[@Name='param4']='W32Time']]</Select></Query></QueryList>`, 'the QueryList measured against the System log: the four W32Time 7040s and nothing else, keyed by the service KEY name, which is not localised');
  assert.equal(at(root, 'Settings', 'MultipleInstancesPolicy').text, 'IgnoreNew');
  assert.equal(at(root, 'Settings', 'ExecutionTimeLimit').text, 'PT5M');
  assert.equal(at(root, 'Settings', 'DisallowStartIfOnBatteries').text, 'false');
  assert.equal(at(root, 'Actions').attributes.Context, 'System');
  assert.deepEqual(at(root, 'Actions').children.map((a) => a.name), ['Exec'], 'ONE action, an Exec — no COM handler, no second program');
  assert.equal(at(root, 'Actions', 'Exec', 'Command').text, TASK_POWERSHELL);
  assert.equal(at(root, 'Actions', 'Exec', 'Arguments').text, guardArguments(DEFAULTS), 'the decoded Arguments are exactly the action — & escaped on the way in, unescaped on the way out');
  assert.doesNotMatch(guardArguments(DEFAULTS), /EncodedCommand/i, 'plain text, not an encoded payload (own review o6)');
});

critical('the descriptor lets an UNELEVATED reader see the task (research T21) and lets nobody but SYSTEM and administrators change it', () => {
  const aces = GUARD_SDDL.replace(/^D:/, '').match(/\([^)]*\)/g) ?? [];
  assert.deepEqual(aces.sort(), ['(A;;FA;;;BA)', '(A;;FA;;;SY)', '(A;;FR;;;AU)'], 'without the AU read ACE an elevated registration is not even listed to the panel\'s query');
});

critical('removal is "if present" at every step, and never touches the service', () => {
  assert.match(REMOVE_SCRIPT, new RegExp(`DeleteTask\\('windows-time-guard', 0\\) \\} catch \\{ if \\(\\$_\\.Exception\\.HResult -ne ${NOT_FOUND_HRESULT}\\)`));
  assert.match(REMOVE_SCRIPT, /GetTasks\(1\)\)\.Count -eq 0 -and @\(\$folder\.GetFolders\(0\)\)\.Count -eq 0\) \{ \$service\.GetFolder\('\\'\)\.DeleteFolder\('wsl-care', 0\)/);
  assert.match(REMOVE_SCRIPT, /if \(Test-Path -Path 'HKLM:\\SOFTWARE\\wsl-care\\windows-time-guard'\) \{ Remove-Item/);
  assert.doesNotMatch(REMOVE_SCRIPT, /Service -Name|w32tm/);
});

const WINDOWS_ONLY = { skip: process.platform !== 'win32' ? 'Windows PowerShell and Task Scheduler exist on the Windows leg only' : false } as const;

function withFiles<T>(files: Readonly<Record<string, string>>, body: (dir: string) => T): T {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'wt-guard-'));
  try {
    for (const [name, text] of Object.entries(files)) {
      fs.writeFileSync(path.join(dir, name), text, 'utf8');
    }
    return body(dir);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

/** Runs a READ-only check script (asserted free of every mutating word first) with the folder as its one argument. */
function check(script: string, dir: string): string {
  assert.equal(MUTATING.test(script), false, 'a check script may only read');
  const result = childProcess.spawnSync(POWERSHELL, ['-NoProfile', '-NonInteractive', '-Command', `& { $ErrorActionPreference = 'Stop'; ${script} }`, dir], { encoding: 'utf8', timeout: 60_000 });
  assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  return result.stdout;
}

critical('PowerShell\'s parser reads the action, install, remove and query scripts without an error, and names the commands they run', WINDOWS_ONLY, () => {
  const files = { 'guard.ps1': guardScript(DEFAULTS), 'install.ps1': installScript(DEFAULTS), 'remove.ps1': REMOVE_SCRIPT, 'query.ps1': QUERY_SCRIPT };
  const out = withFiles(files, (dir) => check("$e=$null; $t=$null; foreach ($f in 'guard.ps1','install.ps1','remove.ps1','query.ps1') { $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $args[0] $f), [ref]$t, [ref]$e); if ($e.Count -gt 0) { Write-Output ($f + ': ' + $e[0].Message); exit 1 }; $names = $ast.FindAll({ $args[0] -is [System.Management.Automation.Language.CommandAst] }, $true) | ForEach-Object { $_.GetCommandName() } | Where-Object { $_ } | Select-Object -Unique; Write-Output ($f + '=' + ($names -join ',')) }; exit 0", dir));
  const names = Object.fromEntries(out.trim().split(/\r?\n/).map((l) => l.split('=') as [string, string]));
  assert.equal(names['guard.ps1'], 'Get-Service,Set-Service,Get-ItemPropertyValue,Test-WslCareStartAllowed,Test-Path,New-Item,Out-Null,Set-ItemProperty,Start-Service,Join-Path,Start-Sleep', 'the action runs these and nothing else (w32tm by absolute path through &), and no command before the module path is pinned');
  assert.equal(names['install.ps1'], 'Import-Module,Join-Path,New-Object,Register-ScheduledTask,Out-Null', 'pwsh D4: ScheduledTasks by its absolute path first');
  assert.equal(names['remove.ps1'], 'New-Object,Test-Path,Remove-Item,Get-ChildItem,Get-Item');
  assert.equal(names['query.ps1'], 'New-Object,Get-WinEvent,Test-Path,Where-Object,Get-WslCareSummary,ForEach-Object', 'pwsh §11 R4: Test-Path reads the stamp; WR-E2: one pass over every task of the folder adds only Where-Object (the review M1 by-name fallback)');
});

additional('the rate limit\'s decision, extracted from the action\'s syntax tree and run ALONE: inside the window no start, at and past its edge a start, a stamp from the future a start', WINDOWS_ONLY, () => {
  // BigInt: real tick counts (≈ 6.4e17) are past Number's exact integers, and a "one tick" case must stay one tick.
  const window = 10n * 600_000_000n;
  const now = 639_270_671_580_160_127n;
  const cases: readonly (readonly [string, bigint, boolean])[] = [
    ['never started', 0n, true],
    ['a second ago', now - 10_000_000n, false],
    ['one tick inside the window', now - window + 1n, false],
    ['exactly the window ago', now - window, true],
    ['past the window', now - window - 1n, true],
    ['2 h in the future (the clock was stepped back)', now + 72_000_000_000n, true],
    ['2 h ago', now - 72_000_000_000n, true],
  ];
  assert.equal(MUTATING.test(START_ALLOWED_FUNCTION), false, 'the one piece of the action a test runs changes nothing');
  const calls = cases.map(([, last]) => `Test-WslCareStartAllowed ${now} ${last} ${window}`).join('; ');
  const out = withFiles({ 'guard.ps1': guardScript(DEFAULTS) }, (dir) => check(`$t=$null; $e=$null; $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $args[0] 'guard.ps1'), [ref]$t, [ref]$e); $fn = $ast.Find({ $args[0] -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $args[0].Name -eq 'Test-WslCareStartAllowed' }, $true); if ($null -eq $fn) { exit 3 }; . ([ScriptBlock]::Create($fn.Extent.Text)); ${calls}`, dir));
  assert.deepEqual(out.trim().split(/\r?\n/), cases.map(([, , allowed]) => (allowed ? 'True' : 'False')), cases.map(([name]) => name).join(' | '));
});

additional('the status query really RUNS on the Windows leg — unelevated, read-only — and answers a closed state, never "unknown" (own code review k1: the HResult a missing folder throws, measured in Windows PowerShell 5.1)', WINDOWS_ONLY, () => {
  const query = queryRequest(ENV, QUERY_SCRIPT, 30_000) as ProcessRequest;
  assert.equal(MUTATING.test(QUERY_SCRIPT), false, 'it may run here only because it changes nothing');
  const result = childProcess.spawnSync(query.file, [...query.args], { encoding: 'utf8', timeout: 60_000 });
  assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  const state = guardStateFromRead(schedulerReadOf({ kind: 'exited', code: 0, stdout: Buffer.from(result.stdout), stderr: Buffer.alloc(0) }));
  assert.notEqual(state.kind, 'unknown', result.stdout);
  assert.match(result.stdout, /^channel=(enabled|disabled|unknown)$/m);
  // WR-E2 review B2, on the REAL output: the folder's lines come before the first task, so the channel is the folder's, never a task's.
  const out = result.stdout;
  assert.ok(out.indexOf('channel=') >= 0 && out.indexOf('channel=') < out.indexOf('folder='), 'channel= is printed before folder=');
  assert.ok(!/\ntask=[\s\S]*\nchannel=/.test(out), 'no channel= after a task section opened');
  assert.match(out, /^user=S-1-5-21-[\d-]+$/m);
});
