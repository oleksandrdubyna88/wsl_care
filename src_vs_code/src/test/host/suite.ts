import * as assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';
import * as vscode from 'vscode';

import { BUNDLED_DAEMON } from '../../client/handshake';
import { FIELD_MAP } from '../../panel/fieldMap';
import { CLOSED_REASON } from '../../process/runner';
import type { WslCareTestApi } from '../../testApi';
import { DEFAULT_TARGET } from '../../wsl/distroTarget';

/**
 * The extension-host scenarios: run INSIDE a real VS Code by `scripts/run-host.mjs` (`@vscode/test-electron`, 1.85.0
 * and stable), against the extension as it ships (`dist/extension.js`). They prove what only an extension host can:
 * the extension activates, the status-bar item shows the daemon's answer, the webview panel renders, and — the
 * polling policy's whole point — NO `-d` call is made while the distribution is stopped or the window unfocused, and a
 * Test-mode run without the fake starts nothing at all. Every observation is through the runner seam's call log and
 * the test API `activate` returns in Test mode only (`testApi.ts`).
 *
 * Not `node:test` and not mocha: test-electron hands a pass / fail back through a thrown error, so the list below is
 * a way of REPORTING (as in ConnectOtherAIs' host suite) — one framework in the repository, not two. An empty list
 * throws, so a launch that ran nothing is red.
 */

/** `<publisher>.<name>` from the manifest — the publisher changes at the E5 live gate, and this follows it. */
const MANIFEST = JSON.parse(fs.readFileSync(path.join(__dirname, '..', '..', '..', 'package.json'), 'utf8')) as { publisher: string; name: string; version: string };
const EXTENSION_ID = `${MANIFEST.publisher}.${MANIFEST.name}`;
const MODE = process.env.WSL_CARE_HOST_MODE ?? '';
const SCENARIO_FILE = process.env.WSL_CARE_FAKE_SCENARIO ?? '';
const PASSED_FILE = process.env.WSL_CARE_HOST_PASSED ?? '';
const WINDOWS = process.platform === 'win32';
const RAM_LINE = 'WSL RAM 33% · swap 0.0G · 10 containers';

interface Scenario {
  readonly name: string;
  readonly run: (api: WslCareTestApi) => Promise<void>;
}

function pause(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/** Wait until `check` holds, or fail naming `what` after `ms`. */
async function until(what: string, check: () => boolean, ms = 30_000): Promise<void> {
  const deadline = Date.now() + ms;
  while (!check()) {
    if (Date.now() > deadline) {
      throw new Error(`timed out waiting for: ${what}`);
    }
    await pause(100);
  }
}

/** Rewrites the fake's scenario between scenarios (the fake reads it at every call). */
function scenario(patch: Record<string, unknown>): void {
  const current = JSON.parse(fs.readFileSync(SCENARIO_FILE, 'utf8')) as Record<string, unknown>;
  fs.writeFileSync(SCENARIO_FILE, JSON.stringify({ ...current, ...patch }));
}

/** Runs `work` while the daemon answers as release `version`; the golden status is of a build from source, which is offered no update. */
async function asRelease(version: string, work: () => Promise<void>): Promise<void> {
  const { answers } = JSON.parse(fs.readFileSync(SCENARIO_FILE, 'utf8')) as { answers: string };
  const copy = fs.mkdtempSync(path.join(path.dirname(SCENARIO_FILE), 'answers-'));
  fs.cpSync(answers, copy, { recursive: true });
  const status = path.join(copy, 'status.json');
  fs.writeFileSync(status, JSON.stringify({ ...JSON.parse(fs.readFileSync(status, 'utf8')) as object, productVersion: `${version}+abc` }));
  scenario({ answers: copy });
  try {
    await work();
  } finally {
    scenario({ answers });
    fs.rmSync(copy, { recursive: true, force: true });
  }
}

function daemonCalls(api: WslCareTestApi): string[] {
  return api.calls().filter((c) => c.startsWith('-d '));
}

const RUNNING = { distros: [{ name: 'Ubuntu', running: true }], startable: false };
/** The two questions of a list round (`listDistros`) — also the picked road's own two. */
const LIST_ROUND = ['-l -v', '--list --running --quiet'];
const DEBIAN = '-d Debian --cd / --exec /opt/wsl-care/bin/wsl-care';
const TWO = { distros: [{ name: 'Ubuntu', running: true }, { name: 'Debian', running: true }], defaultDistro: 'Ubuntu', startable: false };
const STOPPED = { distros: [{ name: 'Ubuntu', running: false }], startable: false };

/** Every mode: the running bundle is the one built for this manifest's version (scripts/bundle.mjs's stamp). */
const STAMPED: Scenario = {
  name: 'the running bundle carries the build stamp of the manifest version',
  run: async (api) => assert.equal(api.buildVersion(), MANIFEST.version),
};

/** Opens the Machines page and waits for its own check of this WSL, so that no call of it reaches the next scenario. */
async function openMachines(api: WslCareTestApi): Promise<void> {
  await vscode.commands.executeCommand('wslCare.installDaemon');
  await until('the Machines page checked this WSL', () => !/^(not checked yet|checking…)$/.test(api.machinesPage().controller.view().rows[0]?.works ?? 'checking…'));
}

/** Presses *Install* or *Update* of this WSL. */
async function install(api: WslCareTestApi, answer: boolean): Promise<void> {
  api.install().answer = answer;
  await api.machinesPage().controller.receive({ type: 'install', key: 'wsl' });
}

const WINDOWS_FAKE: readonly Scenario[] = [
  {
    name: 'activates in Test mode with the fake runner',
    run: async (api) => assert.equal(api.runnerKind(), 'fake'),
  },
  STAMPED,
  {
    name: 'the Help page opens, and a call for another article uses the same tab',
    run: async () => {
      const tabs = (): number => vscode.window.tabGroups.all.flatMap((group) => group.tabs).filter(({ label }) => label === 'AI OS Care — Help').length;
      await vscode.commands.executeCommand('wslCare.openHelp');
      await until('the tab of the Help page', () => tabs() === 1);
      await vscode.commands.executeCommand('wslCare.openHelp', 'ask-ai');
      assert.equal(tabs(), 1);
      await vscode.commands.executeCommand('workbench.action.closeActiveEditor');
    },
  },
  {
    name: 'the Machines page opens, checks this WSL, and installs in ONE root terminal of it only after a yes',
    run: (api) => asRelease('0.1.0', async () => {
      scenario(RUNNING);
      await api.refreshPanel();
      await openMachines(api);
      assert.match(api.machinesPage().controller.view().rows[0]?.works ?? '', /^(yes|no: )/);
      await install(api, false);
      assert.equal(api.install().prompts.length, 1, JSON.stringify(api.machinesPage().controller.view()));
      assert.equal(api.install().terminals.length, 0);
      await install(api, true);
      const [terminal] = api.install().terminals;
      assert.ok(terminal !== undefined);
      assert.match(terminal.shellPath, /^[A-Za-z]:\\.*\\System32\\wsl\.exe$/i);
      assert.deepEqual(terminal.shellArgs.slice(0, 4), ['-d', 'Ubuntu', '-u', 'root']);
      assert.deepEqual(daemonCalls(api).filter((c) => c.includes('update')), [], 'nothing of it reached the runner');
    }),
  },
  {
    name: 'the focused window asks status and the status-bar item shows the RAM line, coloured warn by the golden host.compression',
    run: async (api) => {
      scenario(RUNNING);
      // Quiesce first: activation's own focused tick, or a window-state event the real window sent while focus was not
      // overridden, may still have a `status` in flight — and the client SHARES a run in flight, so this scenario's
      // focus would log no request of its own (observed twice on stable 1.140.0, 2026-10-04: `actual []`).
      api.setFocused(false);
      await api.settled();
      api.resetCalls();
      api.setFocused(true);
      await api.settled();
      assert.deepEqual(daemonCalls(api), ['-d Ubuntu --cd / --exec /opt/wsl-care/bin/wsl-care status --json']);
      assert.equal(api.statusBar().text, RAM_LINE);
      // E15.S5: the HEAD golden's captured full run read 9.86 GiB of Memory Compression, above the provisional 8 GiB of
      // thresholds.hostCompressionWarnGb, so the real daemon's status colours the bar warn (statusBar.test pins the same golden).
      assert.equal(api.statusBar().level, 'warn');
    },
  },
  {
    // E19.S2b: the poller's Windows read, wired in extension.ts.
    name: 'E19.S2b: the focused window also asks the bundled exe status --json — by the exe absolute path, with no -d',
    run: async (api) => {
      const extension = vscode.extensions.getExtension(EXTENSION_ID);
      assert.ok(extension !== undefined);
      scenario({ ...RUNNING, bundledExe: path.win32.join(extension.extensionUri.fsPath, 'bin', 'wsl-care.exe') });
      api.setFocused(false);
      await api.settled();
      api.resetCalls();
      api.setFocused(true);
      await api.settled();
      assert.deepEqual(api.calls().filter((c) => !c.startsWith('-d ')).filter((c) => c.endsWith('status --json')), ['status --json'], "ONE bare status --json: the bundled exe, no wsl.exe -d in front");
      assert.equal(daemonCalls(api).filter((c) => c.endsWith('status --json')).length, 1, "and the distribution own status, once");
    },
  },
  {
    name: 'opening the panel asks preview and doctor once and the webview renders its ten figures',
    run: async (api) => {
      api.resetCalls();
      await vscode.commands.executeCommand('wslCare.openPanel');
      await until('the panel asked doctor', () => api.calls().some((c) => c.endsWith('doctor --json')));
      await api.settled();
      await until('the webview reported its figures', () => api.lastRendered() === 10);
      assert.deepEqual(['preview --all --json', 'doctor --json'].map((verb) => daemonCalls(api).filter((c) => c.endsWith(verb)).length), [1, 1]);
    },
  },
  {
    // E7.S5a (own Fable review of the code, finding 8): the Windows row's happy path in a real extension host — the bundled
    // exe is asked by the absolute path under the extension's own folder, and the fake answers only that exact file.
    name: 'the panel\'s Windows row: the bundled exe answers --version by its absolute path and the row says it is the build carried',
    run: async (api) => {
      const extension = vscode.extensions.getExtension(EXTENSION_ID);
      assert.ok(extension !== undefined);
      scenario({ ...RUNNING, bundledExe: path.win32.join(extension.extensionUri.fsPath, 'bin', 'wsl-care.exe'), bundledVersion: `${BUNDLED_DAEMON}+fake` });
      await api.bundled().refresh();
      assert.deepEqual(api.bundled().view(), { line: `Windows daemon (bundled): ${BUNDLED_DAEMON}+fake — the build this extension carries`, level: 'none' });
    },
  },
  {
    name: 'a stopped distribution: NO -d call on focus, on a poll or on a panel refresh; the bar says "WSL stopped"',
    run: async (api) => {
      scenario(STOPPED);
      api.resetCalls();
      api.setFocused(true);
      await api.tick();
      await api.refreshPanel();
      await api.settled();
      assert.ok(api.calls().length > 0, 'the running check was asked');
      assert.deepEqual(daemonCalls(api), []);
      // The bundled Windows program answers without WSL, so a full Windows drive is named here too (#239). It runs on Windows only.
      assert.equal(api.statusBar().text, WINDOWS ? 'WSL stopped · D: low space' : 'WSL stopped');
    },
  },
  {
    name: 'an unfocused window starts nothing when the interval fires',
    run: async (api) => {
      scenario(RUNNING);
      api.setFocused(false);
      api.resetCalls();
      await api.tick();
      await api.settled();
      assert.deepEqual(api.calls(), []);
    },
  },
  {
    name: 'E6.S3: Clean A4 through the host: the recorded modal, ONE confirm piping its list, then the run followed to ONE runs show',
    run: async (api) => {
      scenario(RUNNING);
      await api.refreshPanel();
      await api.settled();
      const host = api.cleanupHost();
      assert.ok(host.controls().rows.some((r) => r.rowId === 'A4' && r.enabled), JSON.stringify(host.controls()).slice(0, 300));
      api.cleanRecorder().answer = true;
      api.resetCalls();
      const outcome = await host.clean(['A4'], false, DEFAULT_TARGET);
      assert.equal(outcome?.kind, 'handedOff', JSON.stringify(outcome).slice(0, 300));
      assert.equal(api.cleanRecorder().modals.at(-1)?.message, 'Clean A4 in "Ubuntu"?');
      assert.deepEqual(daemonCalls(api).filter((c) => c.includes('--confirm')), ['-d Ubuntu -u root --cd / --exec /opt/wsl-care/bin/wsl-care act A4 --confirm --manual --detach --only - --json']);
      assert.equal(host.journal.entries().length, 1, 'the started run is in globalState');
      await host.follower.tick();
      await api.settled();
      assert.equal(daemonCalls(api).filter((c) => c.includes(' runs show ')).length, 1);
      assert.deepEqual(host.journal.entries(), [], 'its terminal answer was shown');
    },
  },
  {
    name: 'the Logs page opens from its title command with both halves: every field-map row of now, and the history of the persisted period, read unprivileged',
    run: async (api) => {
      scenario(RUNNING);
      api.resetCalls();
      await vscode.commands.executeCommand('wslCare.openLogs');
      const logs = api.logs().controller;
      await until('the Logs page read its answers', () => logs.view().blocks[0]?.state === 'answered' && logs.view().runList.state === 'answered');
      await until('the Logs page reported its blocks', () => logs.lastRendered() === 5);
      await until('the Now half reported its rows', () => api.logs().lastRendered() === FIELD_MAP.length);
      // The page asks for today, which ends in the future; the side panel's totals ask for periods that end now.
      const reads = daemonCalls(api).filter((c) => / (logs|runs) --from /.test(c) && Date.parse(/ --to (\S+)/.exec(c)?.[1] ?? '') > Date.now());
      assert.deepEqual(reads.map((c) => c.split(' ')[6]).sort(), ['logs', 'runs'], JSON.stringify(reads));
      assert.ok(reads.every((c) => c.startsWith('-d Ubuntu --cd / --exec /opt/wsl-care/bin/wsl-care ') && c.endsWith(' --json')), JSON.stringify(reads));
      assert.equal(logs.view().blocks[0]?.lines[0]?.value, '0.3 GB', 'the golden logs answer reached the page');
    },
  },
  {
    name: 'the gear opens the Settings page: it reads the settings once, unprivileged, and draws its rows',
    run: async (api) => {
      scenario(RUNNING);
      api.resetCalls();
      await vscode.commands.executeCommand('wslCare.openSettings');
      const page = api.settingsPage().controller;
      await until('the Settings page read its answer', () => page.view().parts.length > 0);
      const rows = page.view().parts.reduce((sum, part) => sum + part.rows.length, 0);
      await until('the Settings page reported its rows', () => page.lastRendered() === rows);
      assert.deepEqual(daemonCalls(api).filter((c) => / config /.test(c)), ['-d Ubuntu --cd / --exec /opt/wsl-care/bin/wsl-care config get --json']);
    },
  },
  {
    name: 'the page "Cleaning on Windows" opens from its command as one page, starts no cleanup and asks WSL nothing',
    run: async (api) => {
      scenario(RUNNING);
      const pages = (): number => vscode.window.tabGroups.all.flatMap(({ tabs }) => tabs).filter(({ label }) => label === 'AI OS Care — Cleaning on Windows').length;
      api.resetCalls();
      await vscode.commands.executeCommand('wslCare.openWindowsCleaning');
      await until('the page is open', () => pages() === 1);
      await vscode.commands.executeCommand('wslCare.openWindowsCleaning');
      assert.equal(pages(), 1);
      assert.deepEqual([daemonCalls(api).filter((c) => / (act|config) /.test(c)), api.tasksRecorder().requests.length], [[], 0]);
    },
  },
  {
    name: 'E10.S2a: the Archive page opens from its command, asks archive list --json unprivileged ONCE, and the page renders its agent',
    run: async (api) => {
      scenario(RUNNING);
      api.resetCalls();
      await vscode.commands.executeCommand('wslCare.openArchive');
      const archive = api.archivePage().controller;
      await until('the Archive page read its list', () => archive.view().state === 'answered');
      await until('the Archive page reported its agent block', () => archive.lastRendered() === 1);
      // The panel's own refresh may still ask `archive status` and `archive preview`.
      const reads = daemonCalls(api).filter((c) => / archive list /.test(c));
      assert.deepEqual(reads, ['-d Ubuntu --cd / --exec /opt/wsl-care/bin/wsl-care archive list --json'], JSON.stringify(reads));
      assert.equal(archive.view().agents[0]?.agent, 'claude-code', 'the golden list reached the page');
    },
  },
  {
    // E18.W1a-3 (RED 21): a PICKED distribution is read with no UI — the WHOLE call log is asserted, and the default's views do not move.
    name: "E18.W1a: readPicked(Debian) sends exactly the list round, then status, preview and doctor to Debian — each behind the picked road's own two questions; the bar and the rendered rows stay the default's",
    run: async (api) => {
      scenario(TWO);
      api.setFocused(false);
      await api.settled();
      await api.refreshPanel();
      await api.settled();
      const bar = api.statusBar();
      const rendered = api.lastRendered();
      api.resetCalls();
      await api.readPicked('Debian');
      await api.settled();
      const calls = api.calls();
      assert.deepEqual(calls.slice(0, 5), [...LIST_ROUND, ...LIST_ROUND, `${DEBIAN} status --json`]);
      // preview and doctor run at once and each resolves its own target (the picked road's two questions, then its -d), so their six calls interleave
      assert.deepEqual(calls.slice(5).sort(), [...LIST_ROUND, ...LIST_ROUND, `${DEBIAN} doctor --json`, `${DEBIAN} preview --all --json`].sort());
      assert.equal(calls.length, 11);
      assert.deepEqual(api.statusBar(), bar, 'the status bar still shows the default distribution');
      assert.equal(api.lastRendered(), rendered, 'the panel was not re-rendered by a picked read');
    },
  },
  {
    name: 'E18.W1a: readPicked(Debian) while Debian is stopped sends the two list rounds and NOTHING else — and even a startable fake still has Debian stopped afterwards',
    run: async (api) => {
      scenario({ ...TWO, distros: [{ name: 'Ubuntu', running: true }, { name: 'Debian', running: false }], startable: true });
      api.setFocused(false);
      await api.settled();
      api.resetCalls();
      await api.readPicked('Debian');
      await api.settled();
      assert.deepEqual(api.calls(), [...LIST_ROUND, ...LIST_ROUND]);
      const fake = JSON.parse(fs.readFileSync(SCENARIO_FILE, 'utf8')) as { distros: { name: string; running: boolean }[] };
      assert.deepEqual(fake.distros.find((d) => d.name === 'Debian'), { name: 'Debian', running: false }, 'the fake never started it: a read is not a start');
    },
  },
  {
    name: 'E18.W1a: readPicked(Debian) with Debian at WSL version 1 sends the list round, then the picked -l -v alone — no running question, no -d',
    run: async (api) => {
      scenario({ ...TWO, distros: [{ name: 'Ubuntu', running: true }, { name: 'Debian', running: true, version: 1 }], startable: false });
      api.setFocused(false);
      await api.settled();
      api.resetCalls();
      await api.readPicked('Debian');
      await api.settled();
      assert.deepEqual(api.calls(), [...LIST_ROUND, '-l -v']);
      scenario(RUNNING);
    },
  },
  {
    name: '"Start WSL and check" makes the one -d the user asked for',
    run: async (api) => {
      scenario({ ...STOPPED, startable: true });
      api.resetCalls();
      await api.startWsl();
      await api.settled();
      assert.equal(daemonCalls(api).filter((c) => c.endsWith('status --json')).length, 1);
      assert.equal(api.statusBar().text, RAM_LINE);
      scenario(RUNNING);
    },
  },
  {
    name: 'PLAN_gpu_health.md: a disabled GPU marks the bar "GPU off"; Enable a disabled GPU shows the modal first — declined, nothing runs; confirmed, ONE elevated request and the outcome from the re-read',
    run: async (api) => {
      const recorder = api.gpuRecorder();
      const answer = (code: number): Buffer => Buffer.from(['name.0=AMD Radeon AI PRO R9700', 'id.0=PCI\\VEN_1002&DEV_7551&SUBSYS_B0201F4C&REV_C0\\6&2A3DA1BE&0&00000019', `code.0=${code}`, 'adapters=1', ''].join('\r\n'));
      recorder.queryResult = { kind: 'exited', code: 0, stdout: answer(22), stderr: Buffer.alloc(0) };
      await api.gpu().refresh();
      assert.ok(api.statusBar().text.endsWith(' · GPU off'), api.statusBar().text);
      assert.equal(api.statusBar().level, 'critical');

      recorder.answer = false;
      const prompts = recorder.prompts.length;
      await vscode.commands.executeCommand('wslCare.enableGpu');
      await until('the enable modal was shown', () => recorder.prompts.length > prompts);
      assert.match(recorder.prompts.at(-1)?.detail ?? '', /Enable-PnpDevice -InstanceId \$id/);
      assert.equal(recorder.requests.length, 0, 'declined: no elevated request');

      recorder.answer = true;
      recorder.result = { kind: 'exited', code: 0, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) };
      const reports = recorder.reports.length;
      await vscode.commands.executeCommand('wslCare.enableGpu');
      recorder.queryResult = { kind: 'exited', code: 0, stdout: answer(0), stderr: Buffer.alloc(0) };
      await until('the enable reported its outcome', () => recorder.reports.length > reports);
      assert.equal(recorder.requests.length, 1);
      assert.ok(recorder.requests[0]?.args.join(' ').includes('runas'), 'the one request is the elevated launcher');
      assert.match(recorder.reports.at(-1)?.message ?? '', /enabled — code 0/);
      assert.equal(api.statusBar().text.includes('GPU'), false, 'Windows now reports code 0: the mark is gone');
    },
  },
  {
    name: 'a check that is critical is told ONE time over many polls, and the message opens no process',
    run: async (api) => {
      scenario(RUNNING);
      api.setFocused(true);
      const told = (): number => api.healthNotices().filter((text) => text.startsWith('AI OS Care: gpu.adapters is critical: ')).length;
      await until('the message about the graphics card of the golden status', () => told() > 0);
      await api.settled();
      api.resetCalls();
      await api.tick();
      await api.tick();
      await pause(500);
      assert.equal(told(), 1, JSON.stringify(api.healthNotices()));
      assert.ok(daemonCalls(api).every((call) => call.endsWith('status --json')), JSON.stringify(api.calls()));
    },
  },
];

const WINDOWS_CLOSED: readonly Scenario[] = [
  STAMPED,
  {
    name: 'Test mode without the fake starts nothing: every request ends at the closed runner, the fake never ran',
    run: async (api) => {
      assert.equal(api.runnerKind(), 'closed');
      api.setFocused(true);
      await api.settled();
      assert.ok(api.calls().length > 0, 'a request reached the seam');
      assert.ok(api.statusBar().tooltip.includes(CLOSED_REASON), api.statusBar().tooltip);
      const log = (JSON.parse(fs.readFileSync(SCENARIO_FILE, 'utf8')) as { log: string }).log;
      assert.equal(fs.existsSync(log), false, 'the fake was never started');
    },
  },
];

const ELSEWHERE: readonly Scenario[] = [
  STAMPED,
  {
    name: 'off Windows, the Machines page says so and opens no terminal',
    run: async (api) => {
      await openMachines(api);
      await install(api, true);
      assert.match(api.machinesPage().controller.view().rows[0]?.works ?? '', /Windows/);
      assert.equal(api.install().terminals.length, 0);
    },
  },
  {
    name: 'off Windows: the bar says "Windows + WSL only", nothing reaches the runner, and the panel still renders',
    run: async (api) => {
      api.setFocused(true);
      await api.settled();
      assert.equal(api.statusBar().text, 'AI OS Care: Windows + WSL only');
      await vscode.commands.executeCommand('wslCare.openPanel');
      await until('the webview reported that it has no figures', () => api.lastRendered() === 0);
      await api.settled();
      assert.deepEqual(api.calls(), []);
    },
  },
];

function scenarios(): readonly Scenario[] {
  if (!WINDOWS) {
    return ELSEWHERE;
  }

  return MODE === 'fake' ? WINDOWS_FAKE : WINDOWS_CLOSED;
}

async function activated(): Promise<WslCareTestApi> {
  const extension = vscode.extensions.getExtension<WslCareTestApi | undefined>(EXTENSION_ID);
  assert.ok(extension !== undefined, `${EXTENSION_ID} is not installed in this host`);
  const api = await extension.activate();
  assert.ok(api !== undefined, 'in Test mode activate returns the test API');

  return api;
}

/** test-electron's entry point: run every scenario, throw if any failed or none ran. */
export async function run(): Promise<void> {
  const list = scenarios();
  assert.ok(list.length > 0, 'no extension-host scenario selected');
  const api = await activated();
  const failures: string[] = [];
  for (const each of list) {
    try {
      await each.run(api);
      console.log(`  ok   ${each.name}`);
    } catch (error) {
      failures.push(`${each.name}: ${error instanceof Error ? error.message : String(error)}`);
      console.log(`  FAIL ${each.name}`);
    }
  }
  if (failures.length > 0) {
    throw new Error(`${failures.length} of ${list.length} extension-host scenarios failed:\n${failures.join('\n')}`);
  }
  // The last step: `scripts/host-result.mjs` reads it when VS Code itself crashes while it closes.
  fs.writeFileSync(PASSED_FILE, JSON.stringify({ passed: list.length }));
}
