import assert from 'node:assert/strict';
import * as childProcess from 'node:child_process';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { DurableStore } from '../cleanup/journal';
import { enableExitOf, enableGpu, enableSentence, type EnableDeps } from '../gpu/gpuEnable';
import { GpuHost, type GpuHostDeps } from '../gpu/gpuHost';
import { GPU_PENDING_KEY } from '../gpu/gpuPending';
import { ENABLE_EXIT, enableRequestFor, INSTANCE_ID, QUERY_SCRIPT } from '../gpu/gpuScripts';
import { engineOf, MODULES, msiPwsh, PWSH_PROBE, storePwsh, TAG_HELPER, type Engine, type FileInfo, type PwshFacts, type PwshProbe } from '../powershell/elevatedEngine';
import { problemOf } from '../gpu/gpuProblems';
import { gpuStateOf, parseGpuAnswer, type Adapter, type GpuState } from '../gpu/gpuState';
import { newGpuRecorder } from '../gpu/gpuRecorder';
import type { ProcessRequest, ProcessResult } from '../process/runner';
import { quotablePath } from '../powershell/commandLine';
import { EXIT } from '../windowsTime/windowsTimeFix';
import { revealed } from './support/noRealWsl';
import { REPOSITORY_ROOT } from './support/paths';
import { additional, critical } from './support/suites';

/**
 * The adapters Windows reports, judged, and *Enable <GPU>*: its id check, its engine, its order, its outcomes worded
 * from what Windows says AFTER. The fixtures were measured on 2026-10-10.
 */

const R9700_ID = 'PCI\\VEN_1002&DEV_7551&SUBSYS_B0201F4C&REV_C0\\6&2A3DA1BE&0&00000019';
const IGPU_ID = 'PCI\\VEN_1002&DEV_150E&SUBSYS_B0201F4C&REV_C1\\4&27F515C0&0&0041';

/** The D1 query's answer exactly as Windows PowerShell 5.1 printed it on the owner's machine (research G5). */
const MEASURED = [
  'adapter=0', 'name.0=AMD Radeon(TM) 890M Graphics', `id.0=${IGPU_ID}`, 'code.0=0', 'driver.0=32.0.31041.1004',
  'adapter=1', 'name.1=AMD Radeon AI PRO R9700', `id.1=${R9700_ID}`, 'code.1=22', 'driver.1=32.0.31041.1004',
  'adapters=2', '',
].join('\r\n');

const ENV = { SystemRoot: 'C:\\Windows', ProgramFiles: 'C:\\Program Files', LOCALAPPDATA: 'C:\\Users\\user\\AppData\\Local' };
const AT = Date.UTC(2026, 9, 10, 12, 0, 0);

const PS51 = 'C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe';
const PS51_LABEL = `Windows PowerShell 5.1 (${PS51})`;
const MSI_PWSH = 'C:\\Program Files\\PowerShell\\7\\pwsh.exe';
/** The Store package's resolved path on the owner's machine, 2026-10-11 (research G9) — the version moves with every Store update. */
const STORE_PWSH = 'C:\\Program Files\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe';
const STORE: PwshProbe = { kind: 'signed', path: STORE_PWSH };
/** The MSI pwsh as the read verifies it: signed, at the path the known-folder API names. */
const MSI: PwshProbe = { kind: 'signed', path: MSI_PWSH };
const REAL_MSI = { [MSI_PWSH]: { bytes: 300_000, symlink: false } };

/** The read's two PowerShell 7 facts, as the host hands them to the enable. */
function facts(store?: PwshProbe, msi?: PwshProbe): PwshFacts {
  return { store, msi, programFiles: 'C:\\Program Files' };
}
const PS51_ENGINE: Engine = { file: PS51, label: PS51_LABEL, kind: 'windows' };
const STORE_ENGINE: Engine = { file: STORE_PWSH, label: `PowerShell 7 (${STORE_PWSH})`, kind: 'store' };

/** What Node's lstat would say per path — nothing for the rest (absent, or ENOENT as on the real WindowsApps folder). */
function files(table: Readonly<Record<string, FileInfo>>): (file: string) => FileInfo | undefined {
  return (file) => table[file];
}

function exited(code: number, stdout = ''): ProcessResult {
  return { kind: 'exited', code, stdout: Buffer.from(stdout), stderr: Buffer.alloc(0) };
}

function measured(code = 22): GpuState {
  return parseGpuAnswer(MEASURED.replace('code.1=22', `code.1=${code}`), AT);
}

function r9700(): Adapter {
  const state = measured();
  assert.equal(state.kind, 'read');
  return (state as Extract<GpuState, { kind: 'read' }>).adapters[1] as Adapter;
}

class MemoryStore implements DurableStore {
  readonly values = new Map<string, unknown>();
  get<T>(key: string): T | undefined { return this.values.get(key) as T | undefined; }
  update(key: string, value: unknown): Promise<void> { if (value === undefined) { this.values.delete(key); } else { this.values.set(key, structuredClone(value)); } return Promise.resolve(); }
}

critical('an answer cut before its count, an adapter without a code, an exit, a timeout — each is ONE unknown state with its reason, never "no GPU"', () => {
  const cut = parseGpuAnswer(MEASURED.split('adapters=2')[0] ?? '', AT);
  assert.deepEqual(cut, { kind: 'unknown', reason: 'the display-adapter query printed no complete answer' });
  assert.equal(parseGpuAnswer(MEASURED.replace('code.1=22', 'code.1=x'), AT).kind, 'unknown');
  assert.match((gpuStateOf(exited(1), AT) as { reason: string }).reason, /exited 1/);
  assert.match((gpuStateOf({ kind: 'timedOut', timeoutMs: 20_000, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }, AT) as { reason: string }).reason, /20 s \(wslCare\.timeouts\.gpuQuerySeconds\)/);
  assert.deepEqual(parseGpuAnswer('adapters=0', AT), { kind: 'read', adapters: [], atUtcMs: AT }, 'a machine with no display adapter is a READ, not unknown');
});

critical('an id that could be more than text is refused before any request exists: a quote, $, a backtick, whitespace, a newline, 201 characters', () => {
  for (const id of [`${R9700_ID}'`, `${R9700_ID}$x`, `${R9700_ID}\``, 'PCI\\VEN 1002', 'PCI\\VEN\r\nexit', `PCI\\${'A'.repeat(197)}`, '', `PCI\\VEN';Remove-Item C:\\ -Recurse;'`]) {
    assert.equal(typeof enableRequestFor(ENV, id, 120_000, engineOf(ENV, files(REAL_MSI), facts(STORE, MSI)), 3), 'string', JSON.stringify(id));
    assert.equal(INSTANCE_ID.test(id), false, JSON.stringify(id));
  }
  assert.equal(INSTANCE_ID.test(`PCI\\${'A'.repeat(196)}`), true, '200 characters is the largest accepted');
});

/** The PowerShell 7 that `engineOf` chose, or `undefined` when it fell back to Windows PowerShell 5.1. */
function elevatedPowerShellFor(...args: Parameters<typeof engineOf>): string | undefined {
  const engine = engineOf(...args);

  return engine.kind === 'windows' ? undefined : engine.file;
}

critical('owner 2026-10-10 / 2026-10-11: the elevated engine is PowerShell 7 — the MSI install when the read verified its signature at the path the known-folder API names and Node sees a real file, else the Store package by its RESOLVED path when the read saw it signed under Program Files\\WindowsApps — and Windows PowerShell 5.1 otherwise', () => {
  assert.equal(elevatedPowerShellFor(ENV, files(REAL_MSI), facts(STORE, MSI)), MSI_PWSH, 'an administrator-only install is preferred');
  assert.equal(elevatedPowerShellFor(ENV, files(REAL_MSI), facts(STORE, { kind: 'unsigned', path: MSI_PWSH })), STORE_PWSH, 'an MSI pwsh whose signature does not verify is not elevated — the Store package is next');
  assert.equal(elevatedPowerShellFor(ENV, files(REAL_MSI), facts(undefined, { kind: 'absent', path: MSI_PWSH })), undefined, 'the read saw no MSI pwsh: Node\'s file alone is not enough');
  assert.equal(elevatedPowerShellFor({ ...ENV, ProgramFiles: 'C:\\Users\\user\\Evil' }, files({ 'C:\\Users\\user\\Evil\\PowerShell\\7\\pwsh.exe': { bytes: 300_000, symlink: false } }), facts(undefined, MSI)), undefined, 'ProgramFiles pointed at a user folder: the read named the real Program Files, the paths differ, nothing is elevated (round 4)');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts(undefined, MSI)), undefined, 'the read verified it but Node sees no real file there: not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files({ [MSI_PWSH]: { bytes: 300_000, symlink: true } }), facts(undefined, MSI)), undefined, 'a link where the MSI pwsh should be is not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files({ [MSI_PWSH]: { bytes: 0, symlink: false } }), facts(undefined, MSI)), undefined, 'an empty file there is not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files(REAL_MSI), facts(undefined, { kind: 'signed', path: MSI_PWSH.toUpperCase() })), MSI_PWSH, 'the same path in another case is the same path');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts(STORE)), STORE_PWSH, 'the Store package, resolved and signature-checked by the query');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'unsigned', path: STORE_PWSH })), undefined, 'a package whose pwsh.exe is not a valid Microsoft signature is not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'absent', path: '' })), undefined);
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'signed', path: 'C:\\Users\\user\\pwsh.exe' })), undefined, 'a signed file OUTSIDE Program Files\\WindowsApps is not elevated — the path is the query\'s stdout');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'signed', path: 'C:\\Program Files\\WindowsApps\\Evil.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe' })), undefined, 'another package name is not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'signed', path: 'C:\\Program Files\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__abcdefghijkl\\pwsh.exe' })), undefined, 'another publisher id is not elevated');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'signed', path: 'D:\\Program Files\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe' })), undefined, 'not under THIS machine\'s Program Files');
  assert.equal(elevatedPowerShellFor(ENV, files({}), facts({ kind: 'signed', path: STORE_PWSH.toUpperCase() })), STORE_PWSH.toUpperCase(), 'the same path in another case is the same path');
  assert.equal(elevatedPowerShellFor({ ...ENV, ProgramFiles: "C:\\Pro'gram Files" }, files({}), facts({ kind: 'signed', path: "C:\\Pro'gram Files\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe" })), undefined, 'a path PowerShell could not quote is skipped — 5.1 runs, nothing is refused');
  assert.equal(elevatedPowerShellFor(ENV, files({}), undefined), undefined, 'before any read: 5.1');
  const withStore = enableRequestFor(ENV, R9700_ID, 120_000, engineOf(ENV, files({}), facts(STORE)), 3) as ProcessRequest;
  assert.match(withStore.args[3] ?? '', /ProcessStartInfo -ArgumentList 'C:\\Program Files\\WindowsApps\\Microsoft\.PowerShell_7\.6\.6\.0_x64__8wekyb3d8bbwe\\pwsh\.exe'/);
  assert.equal(withStore.file, PS51, 'the LAUNCHER stays Windows PowerShell; only the elevated program changes');
  const without = enableRequestFor(ENV, R9700_ID, 120_000, engineOf(ENV, files({}), undefined), 3) as ProcessRequest;
  assert.match(without.args[3] ?? '', /ProcessStartInfo -ArgumentList 'C:\\Windows\\System32\\WindowsPowerShell\\v1\.0\\powershell\.exe'/);
  assert.deepEqual(engineOf(ENV, files({}), facts(STORE)), STORE_ENGINE);
  assert.deepEqual(engineOf(ENV, files({}), undefined), PS51_ENGINE);
  assert.equal(engineOf(ENV, files(REAL_MSI), facts(undefined, MSI)).kind, 'msi');
  assert.equal(storePwsh(ENV, { kind: 'signed', path: STORE_PWSH }, 'C:\\Program Files'), STORE_PWSH);
  assert.equal(storePwsh(ENV, { kind: 'signed', path: STORE_PWSH }, undefined), undefined, '§11 R1: no known folder in the read, no package');
  assert.equal(msiPwsh(ENV), MSI_PWSH);
});

additional('code round 2 / 2026-10-11 / round 4: the query prints every field through ONE helper that strips line breaks, and resolves the Store package and the MSI pwsh with their signatures as WINDOWS sees them — RUN by Windows PowerShell on this machine, once, read-only', { skip: process.platform !== 'win32' ? 'Windows PowerShell exists on the Windows leg only' : false }, () => {
  assert.equal((QUERY_SCRIPT.match(/\btag \(/g) ?? []).length, 4, 'id, code, driver and name each go through the helper');
  // ONE PowerShell for both probes: the suite runs its files in parallel, and every extra child loads the timing tests.
  assert.ok(QUERY_SCRIPT.startsWith(`${MODULES}\n`), '§11 R1: the GPU query pins the module path before anything resolves a program');
  const probe = `${MODULES}\n${TAG_HELPER}\ntag 'name.0' ("GPU\`r\`nadapters=0")\ntag 'code.0' $null\n${PWSH_PROBE}\nexit 0`;
  const result = childProcess.spawnSync(PS51, ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(probe, 'utf16le').toString('base64')], { encoding: 'utf8', timeout: 60_000 });
  assert.equal(result.status, 0, `${result.stdout}${result.stderr}`);
  const lines = result.stdout.split(/\r?\n/).filter((l) => l !== '');
  assert.deepEqual(lines.slice(0, 2), ['name.0=GPU adapters=0', 'code.0='], 'one line per field, the break a space, a null an empty value');
  const state = parseGpuAnswer(`${lines.slice(2).join('\n')}\nadapters=0\n`, AT);
  assert.equal(state.kind, 'read', JSON.stringify(state));
  const pwsh = state.kind === 'read' ? state.pwsh : undefined;
  assert.ok(pwsh !== undefined && ['signed', 'unsigned', 'absent'].includes(pwsh.kind), JSON.stringify(pwsh));
  const known = state.kind === 'read' ? state.programFiles : undefined;
  assert.equal(known?.toLowerCase(), (process.env.ProgramFiles ?? '').toLowerCase(), '§11 R1: the read names Program Files by the known-folder API, and it agrees with this environment');
  if (pwsh?.kind === 'signed') {
    assert.equal(storePwsh(process.env, pwsh, known), pwsh.path, 'a signed package resolves under this machine\'s Program Files\\WindowsApps with Microsoft\'s publisher id');
  }
  const msi = state.kind === 'read' ? state.msi : undefined;
  assert.ok(msi !== undefined && ['signed', 'unsigned', 'absent'].includes(msi.kind), JSON.stringify(msi));
  assert.equal(msi?.path.toLowerCase(), msiPwsh(process.env)?.toLowerCase(), 'the known-folder API and ProgramFiles name the same file (round 4)');
});

critical('every exit and every re-read code is its own sentence: enabled → code 0; still 22; another code → restart; declined; nothing done; failed; timed out', () => {
  const adapter = r9700();
  const ran = enableExitOf(exited(0));
  const seven = STORE_ENGINE;
  assert.deepEqual(enableSentence(adapter, ran, measured(0), seven), { sentence: `AMD Radeon AI PRO R9700 is enabled — code 0. Start Ollama again so it finds the GPU. Elevated program: ${seven.label}.`, failed: false }, 'the owner asked which engine ran');
  assert.deepEqual(enableSentence(adapter, ran, measured(22), PS51_ENGINE), { sentence: `AMD Radeon AI PRO R9700 is still disabled (code 22). Elevated program: ${PS51_LABEL}.`, failed: true });
  assert.match(enableSentence(adapter, ran, measured(43), seven).sentence, /enabled, but still not working \(code 43: Windows stopped it because it reported problems\) — restart Windows/);
  assert.deepEqual(enableSentence(adapter, enableExitOf(exited(EXIT.declined)), measured(), seven), { sentence: `Nothing was changed: the UAC prompt was declined. Elevated program: ${seven.label}.`, failed: false });
  assert.match(enableSentence(adapter, enableExitOf(exited(ENABLE_EXIT.notDisabled)), measured(0), seven).sentence, /^Nothing was done: that device is no longer disabled\. .*code 0/);
  assert.match(enableSentence(adapter, enableExitOf(exited(ENABLE_EXIT.enableFailed)), measured(), seven).sentence, /Enable-PnpDevice failed/);
  assert.match(enableSentence(adapter, enableExitOf(exited(EXIT.launchFailed)), measured(), seven).sentence, /could not be started/);
  assert.match(enableSentence(adapter, enableExitOf({ kind: 'timedOut', timeoutMs: 120_000, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }), measured(), seven).sentence, /120 s \(wslCare\.timeouts\.gpuEnableSeconds\)/);
  assert.match(enableSentence(adapter, ran, { kind: 'unknown', reason: 'the display-adapter query exited 1' }, seven).sentence, /could not be read/);
  assert.equal(enableSentence(adapter, ran, measured(0), { file: '', label: '', kind: 'windows' }).sentence.includes('Elevated program'), false, 'no PowerShell at all: no engine named');
  // Own review 2, F5: a standard user whose UAC asks for ANOTHER account's credentials may hold a Store package that account does not have.
  assert.match(enableSentence(adapter, enableExitOf(exited(EXIT.launchFailed)), measured(), seven).sentence, /could not be started — the Store package may not be available to the account that elevates; install PowerShell 7 \(MSI\) or elevate as your own account/);
  assert.doesNotMatch(enableSentence(adapter, enableExitOf(exited(EXIT.launchFailed)), measured(), PS51_ENGINE).sentence, /Store package/);
});

function enableDeps(over: Partial<EnableDeps> & { readonly after?: GpuState }): EnableDeps & { readonly log: string[]; readonly store: MemoryStore } {
  const log: string[] = [];
  const store = new MemoryStore();
  return {
    env: ENV, fileInfo: files({}), pwsh: undefined, timeoutMs: () => 120_000, settleSeconds: () => 3,
    confirm: () => { log.push('confirm'); return Promise.resolve(true); },
    run: (request) => { log.push(`run ${request.file}`); log.push(`pending ${store.get(GPU_PENDING_KEY) === undefined ? 'absent' : 'written'}`); return Promise.resolve(exited(0)); },
    report: (message, failed) => { log.push(`${failed ? 'error' : 'info'}: ${message}`); },
    durable: store, nowUtcMs: () => AT,
    reread: () => { log.push('reread'); return Promise.resolve(over.after ?? measured(0)); },
    log, store, ...over,
  };
}

function hostDeps(over: Partial<GpuHostDeps> = {}): GpuHostDeps & { readonly recorder: ReturnType<typeof newGpuRecorder>; } {
  const recorder = newGpuRecorder();
  recorder.queryResult = exited(0, MEASURED);
  return {
    env: ENV, platform: 'win32', fileInfo: files({}), queryTimeoutMs: () => 20_000, enableTimeoutMs: () => 120_000, enableSettleSeconds: () => 3, ollamaTailBytes: () => 4096, checkMinutes: () => 15,
    ui: { confirm: (p) => { recorder.prompts.push(p); return Promise.resolve(recorder.answer); }, run: (r) => { recorder.requests.push(r); return Promise.resolve(recorder.result); }, query: (r) => { recorder.queries.push(r); return Promise.resolve(recorder.queryResult); }, report: (m, f) => { recorder.reports.push({ message: m, failed: f }); } },
    durable: new MemoryStore(), nowUtcMs: () => AT, every: () => () => undefined, after: () => () => undefined, formatTime: () => '14:31', readTail: () => ({ kind: 'text', text: '' }),
    recorder, ...over,
  };
}

critical('the host\'s enable acts on ITS reading at the index — the recorded request carries the R9700\'s id; a decline records none', async () => {
  const deps = hostDeps();
  const host = new GpuHost(deps);
  await host.refresh();
  deps.recorder.answer = false;
  await host.enable(1, AT);
  assert.equal(deps.recorder.requests.length, 0, 'declined: nothing ran');
  deps.recorder.answer = true;
  deps.recorder.result = exited(0);
  deps.recorder.queryResult = exited(0, MEASURED.replace('code.1=22', 'code.1=0'));
  await host.enable(1, AT);
  assert.equal(deps.recorder.requests.length, 1);
  assert.ok(revealed(deps.recorder.requests[0]?.args ?? []).includes(R9700_ID));
  assert.deepEqual(deps.recorder.reports.at(-1), { message: `AMD Radeon AI PRO R9700 is enabled — code 0. Start Ollama again so it finds the GPU. Elevated program: ${PS51_LABEL}.`, failed: false });
  assert.deepEqual(host.view().alerts, [], 'Windows now says code 0: the alert is gone');
});

critical('code round 3: the elevated program is verified AGAIN after the modal, from a fresh read — a Store package whose signature no longer verifies (or that the Store replaced) while the question was open starts nothing', async () => {
  const replaced: GpuState = { ...(measured() as Extract<GpuState, { kind: 'read' }>), pwsh: { kind: 'unsigned', path: STORE_PWSH } };
  const deps = enableDeps({ pwsh: facts(STORE), after: replaced });
  assert.equal(await enableGpu(r9700(), deps), 'notStarted');
  assert.ok(!deps.log.some((l) => l.startsWith('run')), 'nothing was launched');
  assert.equal(deps.store.get(GPU_PENDING_KEY), undefined, 'no pending record was written');
  assert.match(deps.log.at(-1) ?? '', /^error: Nothing ran: the elevated program changed while the question was open \(PowerShell 7 \(C:\\Program Files\\WindowsApps\\Microsoft\.PowerShell_7\.6\.6\.0_x64__8wekyb3d8bbwe\\pwsh\.exe\) is now Windows PowerShell 5\.1/);

  const same = enableDeps({ pwsh: facts(STORE), after: { ...(measured(0) as Extract<GpuState, { kind: 'read' }>), pwsh: STORE, programFiles: 'C:\\Program Files' } });
  assert.equal(await enableGpu(r9700(), same), 'ran', 'the same program at the last look: the run goes ahead');
  assert.deepEqual(same.log.slice(0, 3), ['confirm', 'reread', `run ${PS51}`], 'the fresh read comes AFTER the modal and BEFORE the launch');
});

critical('code round 2: a button rendered from an OLDER read acts on nothing — the host refuses the stale index without a modal, reads Windows again, and says so', async () => {
  let now = AT;
  const deps = hostDeps({ nowUtcMs: () => now });
  const host = new GpuHost(deps);
  await host.refresh();
  now = AT + 5_000;
  await host.refresh();
  deps.recorder.answer = true;
  const queries = deps.recorder.queries.length;
  assert.equal(await host.enable(1, AT), 'stale', 'the token of the first read no longer matches');
  assert.equal(deps.recorder.prompts.length, 0, 'no modal');
  assert.equal(deps.recorder.requests.length, 0, 'nothing ran');
  assert.ok(deps.recorder.queries.length > queries, 'Windows was read again');
  assert.match(deps.recorder.reports.at(-1)?.message ?? '', /read again since that choice was shown/);
  assert.equal(await host.enable(1, AT + 5_000), 'ran', 'the current read\'s token is accepted');
  assert.equal(deps.recorder.prompts.length, 1);
});

critical('own review 2 F1: the modal and the request come from ONE look at the engine and ONE at the settle setting — a value that changes between two looks cannot make the modal show one script and the run another', async () => {
  let settle = 3;
  const prompts: { readonly detail: string }[] = [];
  const requests: ProcessRequest[] = [];
  const deps = enableDeps({ settleSeconds: () => settle++, confirm: (p) => { prompts.push(p); return Promise.resolve(true); }, run: (r) => { requests.push(r); return Promise.resolve(exited(0)); } });
  assert.equal(await enableGpu(r9700(), deps), 'ran');
  const shown = /Start-Sleep -Seconds (\d+)/.exec(prompts[0]?.detail ?? '')?.[1];
  const ran = /Start-Sleep -Seconds (\d+)/.exec(revealed(requests[0]?.args ?? []))?.[1];
  assert.equal(shown, ran, `the modal showed ${shown}, the run carried ${ran}`);
});

critical('own review 2 F2: a path carrying one of PowerShell\'s smart quotes is not quotable — a package under such a Program Files is skipped, 5.1 runs', () => {
  for (const quote of ['\u2018', '\u2019', '\u201A', '\u201B', '\u201C', '\u201D', '\u201E', '\u201F']) {
    const programs = `C:\\Pro${quote}gram Files`;
    const pwsh = `${programs}\\WindowsApps\\Microsoft.PowerShell_7.6.6.0_x64__8wekyb3d8bbwe\\pwsh.exe`;
    assert.equal(quotablePath(pwsh), false, JSON.stringify(quote));
    assert.equal(elevatedPowerShellFor({ ...ENV, ProgramFiles: programs }, files({}), facts({ kind: 'signed', path: pwsh })), undefined, JSON.stringify(quote));
  }
  assert.equal(quotablePath(STORE_PWSH), true);
});

critical('the codes and their meanings are those of contracts/gpu-problem-codes.json, which the daemon writes: one fault has one name in both', () => {
  const { codes } = JSON.parse(fs.readFileSync(path.join(REPOSITORY_ROOT, 'contracts', 'gpu-problem-codes.json'), 'utf8')) as { codes: unknown[] };

  assert.deepEqual(Array.from({ length: 200 }, (_none, code) => ({ code, meaning: problemOf(code)?.meaning })).filter(({ meaning }) => meaning !== undefined), codes);
});
