import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';

import type { BuildFoldersView } from '../cleanup/buildFoldersView';
import { wslcView, type WslcFacts, type WslcView } from '../cleanup/wslcView';
import type { Modal } from '../cleanup/modalText';
import type { ReadOutcome } from '../client/outcome';
import type { ProcessResult } from '../process/runner';
import { ruleOf, isLooser, type SettingValue } from '../settingsPage/keyRules';
import { CLEANING, LIMITS, WARNINGS } from '../settingsPage/keyTexts';
import { SettingsController } from '../settingsPage/settingsController';
import { SettingsFlow } from '../settingsPage/settingsFlow';
import type { SettingRow, SettingsView, WslcSettingsBlock } from '../settingsPage/settingsView';
import { DEFAULT_NUMBERS } from '../settings/numbers';
import { FALLBACK_LIMITS } from '../shared/daemonLimits';
import { Element, runPageScript } from './support/pageHarness';
import { EXTENSION_ROOT, REPOSITORY_ROOT } from './support/paths';
import { exited } from './support/recordingRunner';
import { critical } from './support/suites';

/** The Settings page: what it writes, what it asks first, and when it writes nothing. The daemon is a table of values. */

interface ContractKey { readonly name: string; readonly default: SettingValue; readonly machineOnly: boolean; readonly daemonUnused: boolean; readonly safeDirection: string; readonly shape: string }

const CONTRACT = (JSON.parse(fs.readFileSync(path.join(REPOSITORY_ROOT, 'contracts', 'config-keys.json'), 'utf8')) as { keys: readonly ContractKey[] }).keys;

const CONFIG = ['-d', 'Ubuntu', '--cd', '/', '--exec', '/opt/wsl-care/bin/wsl-care', 'config'];

class World {
  readonly values = new Map<string, unknown>(CONTRACT.map((key) => [key.name, key.default]));
  readonly mine = new Set<string>();
  readonly modals: Modal[] = [];
  readonly writes: string[][] = [];
  readonly views: SettingsView[] = [];
  /** The old build folders as the host of the machine gives them, and what came of the page's messages. */
  folders: BuildFoldersView | undefined;
  readonly cleans: [number, string][] = [];
  readonly blocks: unknown[] = [];
  /** The same for WSL containers. */
  containers: WslcView | undefined;
  readonly pressed: unknown[] = [];
  readonly wslcPosts: (readonly WslcSettingsBlock[])[] = [];
  forgotten = 0;
  shown = 0;
  extra: Record<string, unknown> = {};
  runs: ReadOutcome = { kind: 'read', read: 'runs', distro: 'Ubuntu', body: { runs: [{ trigger: 'timer', startedAt: '2026-12-30T18:00:00Z', wouldFreeBytes: null }, { trigger: 'timer', startedAt: '2026-12-30T14:00:00Z', wouldFreeBytes: 41_000_000_000 }] } };
  distro = 'Ubuntu';
  skips: unknown;
  server: string | undefined;
  /** What the person answers; it may change the world while the question is open. */
  answer: () => boolean | Promise<boolean> = () => true;
  ending: (args: readonly string[]) => ProcessResult | Promise<ProcessResult> = (args) => this.written(args);
  readBack: () => ReadOutcome = () => this.config();
  readonly controller = new SettingsController({
    server: () => this.server, machine: () => `${this.server ?? 'wsl'}|${this.distro}`, read: () => Promise.resolve(this.config()), skips: () => this.skips,
    flow: (bound) => new SettingsFlow({
      bound, read: (request) => Promise.resolve(request.read === 'runs' ? this.runs : this.writes.length > 0 ? this.readBack() : this.config()),
      target: () => Promise.resolve({ wsl: 'C:\\Windows\\System32\\wsl.exe', distro: this.distro }), confirm: (modal) => { this.modals.push(modal); return Promise.resolve(this.answer()); },
      runner: (request) => { if (request.args.includes('update')) { return Promise.resolve(this.auto(request.args)); } assert.deepEqual(request.args.slice(0, 7), CONFIG); this.writes.push(request.args.slice(7)); return Promise.resolve(this.ending(request.args.slice(7))); },
      numbers: () => DEFAULT_NUMBERS, limits: () => FALLBACK_LIMITS, wallNow: () => Date.parse('2026-12-31T12:00:00Z'),
    }),
    buildFolders: { view: () => this.folders, clean: (days, distro) => { this.cleans.push([days, distro]); return Promise.resolve(); }, forget: () => { this.forgotten += 1; } },
    wslContainers: { view: () => this.containers, clean: (...press) => { this.pressed.push(press); return Promise.resolve(); }, stop: () => { this.pressed.push('stop'); }, forget: () => undefined },
    postWslc: (blocks) => { this.wslcPosts.push(blocks); },
    postBuildFolders: (block) => { this.blocks.push(block); }, showBuildFolders: () => { this.shown += 1; },
    post: (view) => { this.views.push(view); }, extensionSettings: assert.fail, logDatabase: assert.fail, chooseArchiveFolder: () => Promise.resolve(),
  });

  /** `update auto on|off`, as root. */
  auto(args: readonly string[]): ProcessResult {
    this.writes.push([...args]);
    this.values.set('update.auto', args.at(-1) === 'on');

    return exited(0, 'automatic updates are x\n');
  }

  written([verb, key = '', value = '']: readonly string[]): ProcessResult {
    const known = CONTRACT.find((k) => k.name === key) ?? assert.fail(key);
    const spelt: unknown = known.shape === 'textList' ? value.split(',').filter((m) => m !== '') : known.shape === 'text' ? value : JSON.parse(value === '' ? 'null' : value);
    this.values.set(key, verb === 'reset' ? known.default : spelt);

    return exited(0, `${key} = x\n`);
  }

  config(): ReadOutcome {
    const values = [...this.values].map(([key, value]) => ({ key, value, layer: this.mine.has(key) ? 'user' : 'default' }));

    return { kind: 'read', read: 'configGet', distro: this.distro, body: { schemaVersion: 1, observeOnly: false, configError: [], values, ...this.extra } };
  }

  static async open(change: (w: World) => void = () => undefined): Promise<World> {
    const w = new World();
    change(w);
    await w.controller.receive({ type: 'ready' });

    return w;
  }

  view(): SettingsView {
    return this.controller.view();
  }

  row(key: string): SettingRow {
    return this.view().parts.flatMap((part) => part.rows).find((row) => row.key === key) ?? assert.fail(key);
  }

  set(key: string, value: string, generation = this.view().generation): Promise<void> {
    return this.controller.receive({ type: 'set', key, value, generation });
  }

  reset(key: string): Promise<void> {
    return this.controller.receive({ type: 'reset', key, generation: this.view().generation });
  }
}

critical('a safe change is written at once, with exactly one key and one value, and the page shows what the daemon reads back', async () => {
  const w = await World.open();
  await w.set('auto.A6', 'false');
  await w.set('volumes.anonymousOlderThanDays', '5');
  await w.set('processes.families', 'testhost');
  assert.deepEqual(w.writes, [['set', 'auto.A6', 'false'], ['set', 'volumes.anonymousOlderThanDays', '5'], ['set', 'processes.families', 'testhost']]);
  assert.deepEqual(w.modals, []);
  assert.deepEqual([w.row('auto.A6').control, w.view().notice], [{ kind: 'switch', on: false }, 'Saved: processes.families is testhost.']);
});

critical('automatic updates are switched off and on after a question, with the daemon\'s own verb as root and nothing else', async () => {
  const w = await World.open();
  await w.set('update.auto', 'false');
  assert.deepEqual([w.writes, w.row('update.auto').control, w.view().notice], [[['-d', 'Ubuntu', '-u', 'root', '--cd', '/', '--exec', '/opt/wsl-care/bin/wsl-care', 'update', 'auto', 'off']], { kind: 'switch', on: false }, 'Saved: Automatic updates is off.']);
  await w.set('update.auto', 'true');
  assert.deepEqual([w.writes[1]?.at(-1), w.modals.map(({ message }) => message)], ['on', ['Turn off automatic updates?', 'Turn on automatic updates?']]);
  assert.match(w.modals[1]?.detail ?? '', /at least 24 hours old/);
  await w.reset('update.auto');
  await w.set('update.auto', 'on; reboot');
  await w.set('update.check', 'false');
  w.answer = () => false;
  await w.set('update.auto', 'false');
  w.answer = () => { w.distro = 'Debian'; return true; };
  await w.set('update.auto', 'false');
  assert.equal(w.writes.length, 2, 'not for a reset, another value, another key of root, a no, or another distribution');
});

critical('a switch of automatic updates that failed or did nothing is said, and the page shows what the daemon reads back', async () => {
  const lost = await World.open((w) => { w.auto = () => exited(70, '', 'wsl-care: internal error\n'); });
  const refused = await World.open((w) => { w.auto = () => exited(2, '', 'wsl-care: the file is not JSON. Nothing was written.\n'); });
  const same = await World.open((w) => { w.auto = (args) => { w.writes.push([...args]); return exited(0, 'x\n'); }; });
  for (const w of [lost, refused, same]) {
    await w.set('update.auto', 'false');
    assert.deepEqual(w.row('update.auto').control, { kind: 'switch', on: true });
  }
  assert.match(lost.view().notice, /^It is not known if the change was saved/);
  assert.match(refused.view().notice, /not JSON.*Nothing was saved\.$/);
  assert.equal(same.view().notice, 'Saved, but the daemon still uses on for Automatic updates.');
});

critical('a server\'s automatic updates are only shown, an older daemon has no such line, and updates that find nothing say so', async () => {
  const server = await World.open((world) => { world.server = 'web-1'; });
  await server.set('update.auto', 'false');
  assert.deepEqual([server.writes, server.modals, server.row('update.auto').control.kind], [[], [], 'switch']);
  assert.match(server.view().stops.join('\n'), /log in there as root and write them into \/etc\/wsl-care\/config\.json[^]*as root: wsl-care update auto on, or off/);
  const older = await World.open((world) => { for (const key of CONTRACT.filter(({ name }) => name.startsWith('update.'))) { world.values.delete(key.name); } });
  assert.deepEqual(older.view().parts.map(({ id }) => id), ['cleaning', 'limits', 'warnings', 'all']);
  const partly = await World.open((world) => { world.values.delete('update.auto'); });
  await partly.set('update.auto', 'false');
  assert.deepEqual([partly.writes, partly.view().parts[0]?.rows.map(({ key }) => key)], [[], ['update.minAgeHours', 'update.check']]);
  const blind = await World.open((world) => { world.values.set('update.check', false); });
  assert.match(blind.row('update.auto').warning, /update\.check is off/);
  blind.values.set('update.auto', false);
  blind.answer = () => false;
  await blind.set('update.auto', 'true');
  assert.match(blind.modals[0]?.detail ?? '', /will install none/, 'the question promises nothing either');
  blind.values.set('update.auto', true);
  blind.values.set('update.check', true);
  await blind.controller.receive({ type: 'refresh' });
  assert.equal(blind.row('update.auto').warning, '');
});

critical('a cleanup that is on and that the timer of this machine leaves out says so, with the reason', async () => {
  const w = await World.open((world) => { world.skips = { actions: ['A11', 'A5', { toString: null }], reason: 'two accounts log in here' }; });
  assert.deepEqual(['auto.A11', 'auto.A5', 'auto.A6'].map((key) => /two accounts log in here/.test(w.row(key).warning)), [true, false, false], 'A11 is on, A5 is off, and the timer runs A6');
  w.skips = undefined;
  w.server = 'web-1';
  await w.controller.machineChanged();
  assert.equal(w.row('auto.A11').warning, '', 'and nothing of it on the next machine');
});

critical('each change that lets more be removed is asked first, and a no writes nothing', async () => {
  const w = await World.open((world) => { world.answer = () => false; world.mine.add('auto.A6'); });
  for (const [key, value] of [['dryRun', 'false'], ['auto.A5', 'true'], ['volumes.anonymousOlderThanDays', '0'], ['thresholds.memAvailableActPercent', '40'], ['processes.families', 'testhost,node']] as const) {
    await w.set(key, value);
  }
  await w.reset('auto.A6');
  assert.equal(w.modals.length, 6);
  assert.deepEqual(w.writes, []);
  assert.equal(w.view().notice, 'Nothing was saved.');
  const swap = ruleOf('processes.families') ?? assert.fail();
  assert.deepEqual([isLooser(swap, ['a', 'b'], ['a', 'c']), isLooser(swap, ['a', 'b'], ['b'])], [true, false], 'a swap of one member adds one');
  const kept = ruleOf('logging.retentionDays') ?? assert.fail();
  assert.deepEqual([isLooser(kept, 14, 0), isLooser(kept, 0, 14)], [false, true], 'zero days means for ever');
});

critical('folders named for the report are written as they were typed, and the question does not say that more will be removed', async () => {
  const w = await World.open();

  await w.set('walk.repositoryFolders', '/srv/repos, /srv/more');

  assert.match(w.modals[0]?.detail ?? '', /only measures .* No cleanup gets a new folder/);
  assert.doesNotMatch(w.modals[0]?.detail ?? '', /removed or stopped/);
  assert.deepEqual(w.writes.map((argv) => argv.slice(-2)), [['walk.repositoryFolders', '/srv/repos,/srv/more']]);
});

critical('the question before the timer cleans names what is switched on and the last count, and never a count that nobody made', async () => {
  const texts: string[] = [];
  for (const runs of [undefined, { kind: 'read', read: 'runs', distro: 'Ubuntu', body: { runs: [] } }, { kind: 'timedOut', timeoutMs: 1, read: 'runs' }] as const) {
    const w = await World.open((world) => { world.answer = () => false; world.runs = runs ?? world.runs; });
    await w.set('dryRun', 'false');
    texts.push(w.modals[0]?.detail ?? '');
  }
  assert.match(texts[0] ?? '', /Every 4 hours[^]*Docker volumes without a container[^]*counted 41\.0 GB/);
  assert.ok(!/Stopped containers/.test(texts[0] ?? ''), 'a cleanup that is off is not named');
  assert.ok(!/NuGet|Windows temp/.test(texts[0] ?? ''), 'nor one that this timer never does');
  assert.match(texts[0] ?? '', /In the first 7 days after its first run it still only counts/);
  assert.match(texts[1] ?? '', /No timer run of the last 7 days has counted\.$/);
  assert.match(texts[2] ?? '', /could not be read\.$/);
});

critical('the way back to only counting says so, and never that the timer will clean', async () => {
  const w = await World.open((world) => { world.values.set('dryRun', false); world.mine.add('dryRun'); });
  assert.match(w.view().timerLine, /removes what[^]*In the first 7 days/);
  await w.reset('dryRun');
  assert.match(w.modals[0]?.detail ?? '', /will only count and remove nothing/);
  assert.deepEqual([w.modals[0]?.confirm, w.writes], ['Reset', [['reset', 'dryRun']]]);
});

critical('a list keeps the members that this extension does not know, and what the daemon dropped with a write is said', async () => {
  const w = await World.open((world) => { world.values.set('archive.agents', ['claude-code', 'codex', 'manual:mine']); });
  const { control } = w.row('archive.agents');
  assert.ok(control.kind === 'checks' && control.options.some(({ value, on }) => value === 'manual:mine' && on));
  await w.set('archive.agents', 'claude-code,manual:mine');
  assert.deepEqual([w.writes, w.modals], [[['set', 'archive.agents', 'claude-code,manual:mine']], []]);
  w.ending = (args) => ({ ...w.written(args), stderr: Buffer.from('wsl-care: dropped from the user layer because they did not validate: mcpServers.programs.\n') }) as ProcessResult;
  await w.set('auto.A6', 'false');
  assert.deepEqual([w.view().noticeLevel, /The daemon says: dropped from the user layer/.test(w.view().notice)], ['warn', true]);
});

critical('a page that was closed during a write and opened again reads the settings', async () => {
  const w = await World.open();
  w.ending = async (args) => { w.controller.closed(); await w.controller.receive({ type: 'ready' }); return w.written(args); };
  await w.set('auto.A6', 'false');
  assert.deepEqual([w.view().editable, w.row('auto.A6').control], [true, { kind: 'switch', on: false }]);
});

critical('a value that breaks its rule, an unknown key and the archive folder start nothing', async () => {
  const w = await World.open();
  for (const [key, value] of [['volumes.anonymousOlderThanDays', '9999'], ['volumes.anonymousOlderThanDays', '-1'], ['volumes.anonymousOlderThanDays', ''], ['auto.A4', 'yes'], ['processes.families', 'bash'], ['timer.periodHours', '1'], ['no.such', '1'], ['archive.baseFolder', '/mnt/v/a'], ['aiAgents.extra', '[]'], ['auto.A12', 'true'], ['auto.A23', 'false'], ['temp.olderThanDays', '9']] as const) {
    await w.set(key, value);
    assert.match(w.view().notice, /Nothing was saved\.$/, `${key}=${value}`);
  }
  assert.deepEqual([w.writes, w.modals], [[], []]);
  w.mine.add('archive.baseFolder');
  await w.controller.receive({ type: 'refresh' });
  assert.deepEqual([w.row('archive.baseFolder').own, w.row('archive.baseFolder').folder], [false, true], 'only Stop archiving takes the folder away');
  await w.reset('archive.baseFolder');
  assert.deepEqual(w.writes, []);
  await w.controller.receive({ type: 'set', key: 'auto.A6', value: 'false', generation: w.view().generation, more: 1 });
  await w.set('auto.A5', 'true', w.view().generation - 1);
  assert.deepEqual([w.writes, w.modals], [[], []], 'nor a message of another shape, nor a change made on an older view');
});

critical('refused keeps the old value; root may not write; any other ending is unknown and holds every control until a new read', async () => {
  const refused = await World.open((w) => { w.ending = () => exited(2, '', 'wsl-care: too much. Nothing was written.\n'); });
  await refused.set('auto.A6', 'false');
  assert.match(refused.view().notice, /too much/);
  assert.deepEqual([refused.row('auto.A6').control, refused.view().editable], [{ kind: 'switch', on: true }, true]);
  const root = await World.open((w) => { w.ending = () => exited(81, '', 'wsl-care: run it as that user.\n'); });
  await root.set('auto.A6', 'false');
  assert.deepEqual([root.view().editable, root.view().stops], [false, ['The default user of this distribution may not change the settings.']]);
  const lost: readonly ((w: World) => void)[] = [
    (w) => { w.ending = () => ({ kind: 'timedOut', timeoutMs: 1, treeEnded: false, stdout: Buffer.alloc(0), stderr: Buffer.alloc(0) }); },
    (w) => { w.ending = () => exited(70, '', 'wsl-care: internal error\n'); },
    (w) => { w.readBack = () => ({ kind: 'timedOut', timeoutMs: 1, read: 'configGet' }); },
  ];
  for (const how of lost) {
    const w = await World.open(how);
    await w.set('auto.A6', 'false');
    assert.match(w.view().notice, /^It is not known if the change was saved/);
    await w.set('auto.A7', 'false');
    assert.equal(w.writes.length, 1, 'the next change waits for a new read');
    await w.controller.receive({ type: 'refresh' });
    assert.equal(w.view().editable, true);
  }
});

critical('an answer to an old question writes nothing: the setting changed meanwhile, so it is asked again with the new values', async () => {
  const w = await World.open((world) => { world.answer = () => { if (world.modals.length === 1) { world.values.set('auto.A5', true); } return world.modals.length < 2; }; });
  await w.set('dryRun', 'false');
  assert.equal(w.modals.length, 2);
  assert.match(w.modals[1]?.detail ?? '', /Stopped containers/, 'the second question names the cleanup that was switched on under the first');
  assert.deepEqual(w.writes, []);
});

critical('another machine or distribution while the question is open: nothing is written, and the page shows the new one', async () => {
  const moves: readonly ((w: World) => void)[] = [(w) => { w.server = 'web-1'; }, (w) => { w.distro = 'Debian'; }];
  for (const move of moves) {
    const w = await World.open();
    w.answer = async () => { move(w); await w.controller.machineChanged(); return true; };
    await w.set('auto.A5', 'true');
    assert.deepEqual(w.writes, []);
    assert.match(w.view().scope, /web-1|Debian/);
    assert.equal(w.view().editable, w.server === undefined);
  }
  const silent = await World.open();
  silent.distro = 'Debian';
  await silent.set('auto.A6', 'false');
  assert.deepEqual(silent.writes, [], 'also when nobody told the page of the change');
});

critical('one change at a time: a second message starts nothing while a question or a write is open', async () => {
  for (const during of ['answer', 'ending'] as const) {
    let go: () => void = assert.fail;
    const open = new Promise<void>((resolve) => { go = resolve; });
    const w = await World.open();
    const [answer, ending] = [w.answer, w.ending];
    w[during] = (async (args: readonly string[]) => { await open; return during === 'answer' ? answer() : ending(args); }) as never;
    const first = w.set('auto.A5', 'true');
    for (let i = 0; i < 10; i += 1) { await Promise.resolve(); }
    assert.equal(w.view().editable, false);
    await w.set('auto.A6', 'false');
    await w.controller.receive({ type: 'chooseArchiveFolder', generation: w.view().generation });
    w.server = 'web-1';
    await w.controller.machineChanged();
    w.server = undefined;
    await w.controller.machineChanged();
    assert.equal(w.view().editable, false, 'nor after the page went to another machine and back');
    await w.set('auto.A6', 'false');
    go();
    await first;
    assert.deepEqual([w.modals.length, w.writes.length, w.view().editable], [1, during === 'answer' ? 0 : 1, true]);
  }
});

critical('a server\'s settings, and those of a file with an error, are shown and never changed', async () => {
  const server = await World.open((w) => { w.server = 'web-1'; });
  const broken = await World.open((w) => { w.extra = { observeOnly: true, configError: [{ file: '/etc/wsl-care/config.json', line: 7, message: 'unknown key "dryRunn"' }] }; });
  for (const w of [server, broken]) {
    await w.set('auto.A6', 'false');
    await w.reset('auto.A6');
    assert.deepEqual([w.writes, w.modals, w.view().editable], [[], [], false]);
    assert.equal(w.row('auto.A6').control.kind, 'switch');
  }
  assert.ok(broken.view().stops.includes('/etc/wsl-care/config.json, line 7: unknown key "dryRunn"'));
  const ignored = await World.open((w) => { w.extra = { configNotices: [{ file: 'x', line: 1, key: 'volumes.anonymousMaxGb', message: 'only stricter' }] }; });
  assert.equal(ignored.row('volumes.anonymousMaxGb').warning, 'only stricter');
});

critical('every cleanup has its sentence, every setting of the page is one that the daemon knows, and a new one is shown but not changed', async () => {
  const named = [...CLEANING, ...LIMITS, ...WARNINGS].map(({ key }) => key);
  assert.deepEqual(CLEANING.map(({ key }) => key).filter((key) => key.startsWith('auto.')).sort(), CONTRACT.filter((key) => key.name.startsWith('auto.')).map((key) => key.name).sort());
  assert.deepEqual(named.filter((key) => ruleOf(key) === undefined), []);
  assert.deepEqual(CONTRACT.filter((key) => !key.machineOnly && !key.daemonUnused).filter((key) => ruleOf(key.name)?.safeDirection !== key.safeDirection).map((key) => key.name), []);
  const w = await World.open((world) => { world.values.set('future.setting', 12); world.values.delete('disk.wslcWarnGib'); });
  const rows = w.view().parts.flatMap((part) => part.rows.map((row) => row.key));
  assert.deepEqual([rows.includes('future.setting'), rows.includes('disk.wslcWarnGib'), rows.includes('refreshSeconds'), new Set(rows).size === rows.length], [true, false, false, true]);
  assert.deepEqual(w.row('future.setting').control, { kind: 'none', value: '12', why: 'A newer extension can change it.' });
  assert.match(JSON.stringify(w.row('timer.periodHours').control), /Only an administrator/);
});

critical('the page: a number is sent only when it changed, and the focus stays on the setting', async () => {
  const w = await World.open();
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'settings.js'), 'utf8'), { settings: root });
  const show = (view: SettingsView): void => { page.message({ type: 'settings', view: structuredClone(view) }); };
  const sent = (): unknown[] => page.posted.filter((m) => (m as { type: string }).type === 'set');
  show(w.view());
  const { generation } = w.view();
  const days = root.one('input[data-control="volumes.anonymousOlderThanDays"]');
  const apply = root.one('button[data-apply="volumes.anonymousOlderThanDays"]');
  page.focus(days);
  page.key(days, 'Enter');
  assert.deepEqual([sent(), apply.hidden], [[], true], 'an unchanged number is not sent');
  page.type(days, '5');
  assert.equal(apply.hidden, false);
  page.click(apply);
  assert.deepEqual(sent(), [{ type: 'set', key: 'volumes.anonymousOlderThanDays', value: '5', generation }]);
  show({ ...w.view(), editable: false });
  assert.ok(root.all('button[data-control]').every((b) => b.disabled));
  show(w.view());
  assert.equal(page.activeElement?.dataset.control, 'volumes.anonymousOlderThanDays');
  assert.equal(root.one('input[data-control="volumes.anonymousOlderThanDays"]').value, '1', 'a new view shows the setting, not what was typed');
  page.click(root.one('button[data-timer="clean"]'));
  assert.deepEqual(sent().at(-1), { type: 'set', key: 'dryRun', value: 'false', generation });
  w.values.set('dryRun', false);
  w.mine.add('dryRun');
  await w.controller.receive({ type: 'refresh' });
  page.focus(root.one('button[data-timer="clean"]'));
  show({ ...w.view(), generation });
  assert.equal(page.activeElement?.dataset.timer, 'count', 'the pressed button is greyed now, so its neighbour has the focus');
  page.click(root.one('button[data-option="processes.families=node"]'));
  page.click(root.one('button[data-apply="processes.families"]'));
  assert.deepEqual(sent().at(-1), { type: 'set', key: 'processes.families', value: 'dotnet-build-servers,testhost,language-servers,node', generation });
  page.type(root.one('input[data-search]'), 'archive.');
  show(w.view());
  const all = root.one('table[data-settings="all"]').all('tr[data-row]');
  assert.deepEqual([all.some((r) => !r.hidden && r.dataset.row === 'archive.baseFolder'), all.some((r) => !r.hidden && !String(r.dataset.row).includes('archive.'))], [true, false], 'the search stays over a new view');
});

const FOLDERS: BuildFoldersView = { distro: 'Ubuntu', title: 'Old build folders', lines: ['This button uses the age above.'], level: 'none', button: { label: 'Look and clean now…', enabled: true }, holdsAge: false };

critical('old build folders are cleaned only with the age that the page shows, and the age stays while it is used', async () => {
  const w = await World.open((world) => { world.folders = FOLDERS; });
  const press = (days: string, generation = w.view().generation): Promise<void> => w.controller.receive({ type: 'buildFolders', days, generation });
  await press('7');
  await press('30', w.view().generation - 1);
  w.server = 'web-1';
  await press('30');
  w.server = undefined;
  assert.deepEqual(w.cleans, [], 'another age, an older picture, and another machine that the page does not show yet');
  await press('30');
  assert.deepEqual(w.cleans, [[30, 'Ubuntu']]);
  w.folders = { ...FOLDERS, button: { label: 'Look and clean now…', enabled: false }, holdsAge: true };
  await press('30');
  await w.set('buildOutput.olderThanDays', '60');
  assert.deepEqual([w.cleans.length, w.writes], [1, []]);
  assert.match(w.view().notice, /Nothing was saved\.$/);
  w.folders = FOLDERS;
  await w.set('buildOutput.olderThanDays', '60');
  assert.deepEqual([w.writes, w.view().buildFolders?.days], [[['set', 'buildOutput.olderThanDays', '60']], '60']);
  const broken = await World.open((world) => { world.folders = FOLDERS; world.extra = { observeOnly: true, configError: [{ file: 'x', line: 7, message: 'y' }] }; });
  assert.equal(broken.view().buildFolders?.button?.enabled, false);
  const other = await World.open((world) => { world.folders = { ...FOLDERS, distro: 'Debian' }; });
  assert.equal(other.view().buildFolders, undefined, 'the status is still of the distribution that was chosen before');
  const older = await World.open((world) => { world.folders = FOLDERS; world.values.delete('buildOutput.olderThanDays'); });
  assert.equal(older.view().buildFolders, undefined);
});

critical('the command opens the page at the old build folders and starts nothing, and a new state of them is posted alone and once', async () => {
  const w = new World();
  w.folders = FOLDERS;
  w.controller.wantBuildFolders();
  await w.controller.receive({ type: 'ready' });
  assert.deepEqual([w.shown, w.cleans], [1, []]);
  const views = w.views.length;
  w.controller.buildFoldersChanged();
  w.folders = { ...FOLDERS, lines: ['Looking…'] };
  w.controller.buildFoldersChanged();
  w.controller.buildFoldersChanged();
  assert.deepEqual([w.views.length, w.blocks.length, w.forgotten], [views, 1, 0]);
  await w.controller.receive({ type: 'refresh' });
  assert.equal(w.forgotten, 1, 'the person reads again, so an old answer goes');
  const older = new World();
  older.controller.wantBuildFolders();
  await older.controller.receive({ type: 'ready' });
  assert.deepEqual([older.shown, /can not clean old build folders/.test(older.view().notice)], [0, true]);
});

critical('the page: the button stands below its age, waits while another age is typed, and a new state keeps what is typed', async () => {
  const w = await World.open((world) => { world.folders = FOLDERS; });
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'settings.js'), 'utf8'), { settings: root });
  const { generation, buildFolders } = w.view();
  page.message({ type: 'settings', view: structuredClone(w.view()) });
  const rows = root.one('table[data-settings="cleaning"]').children[0]?.children ?? assert.fail();
  const at = rows.findIndex((row) => row.all('[data-folders]').length > 0);
  assert.deepEqual(rows.slice(at - 3, at).map((row) => row.dataset.row), ['auto.A24', 'buildOutput.olderThanDays', 'buildOutput.minGb']);
  const button = (): Element => root.one('button[data-folders-button]');
  const age = root.one('input[data-control="buildOutput.olderThanDays"]');
  page.type(age, '7');
  page.message({ type: 'buildFolders', view: { ...buildFolders, lines: ['a new state'] } });
  page.click(button());
  assert.deepEqual([age.value, button().disabled, root.one('p[data-folders-draft]').hidden, root.one('p[data-folders-line]').textContent], ['7', true, false, 'a new state']);
  assert.deepEqual(page.posted.filter((m) => (m as { type: string }).type === 'buildFolders'), []);
  page.type(age, '30');
  page.message({ type: 'showBuildFolders' });
  assert.equal(page.activeElement, button());
  page.click(button());
  assert.deepEqual(page.posted.at(-1), { type: 'buildFolders', days: '30', generation });
  page.message({ type: 'buildFolders' });
  assert.deepEqual([root.all('button[data-folders-button]').length, root.one('td[data-folders]').hidden], [0, true], 'a daemon that can not clean them');
});

const IDLE_LOOK = { kind: 'idle' } as const;

function containers(facts: Partial<WslcFacts> = {}): WslcView {
  return wslcView({ distro: 'Ubuntu', looks: { A25: IDLE_LOOK, A26: IDLE_LOOK, A27: IDLE_LOOK }, all: IDLE_LOOK, running: undefined, entries: [], blocked: '', lasts: {}, now: Date.parse('2026-12-31T12:00:00Z'), ...facts });
}

const WITH_VOLUME = (world: World): void => { world.containers = containers(); world.values.set('wslContainers.volumes', ['models']); };

critical('a button of WSL containers sends the host the settings that the page shows, and the files wait for the name of a volume', async () => {
  const w = await World.open((world) => { world.containers = containers(); });
  const press = (id: string, generation = w.view().generation): Promise<void> => w.controller.receive({ type: 'wslc', id, generation });
  const files = w.view().wslc.find(({ id }) => id === 'A27') ?? assert.fail();
  assert.deepEqual([files.button?.enabled, files.lines], [false, ['Name a volume above first. Files are removed only in the volumes that you name.']]);
  await press('A27');
  await press('A4');
  await press('A26', w.view().generation - 1);
  w.server = 'web-1';
  await press('A26');
  w.server = undefined;
  assert.deepEqual(w.pressed, [], 'no volume, no button of this name, an older picture, and another machine');
  await press('A26');
  assert.deepEqual(w.pressed, [['A26', { 'wslContainers.unusedDays': 30, 'wslContainers.removeLocalImages': false }, 'Ubuntu']]);
  const named = await World.open(WITH_VOLUME);
  await named.controller.receive({ type: 'wslc', id: 'all', generation: named.view().generation });
  const [[id, shown]] = named.pressed as [[string, Record<string, unknown>]];
  assert.deepEqual([id, Object.keys(shown).sort(), shown['wslContainers.volumes']], ['all', ['keepFiles', 'maxFiles', 'minFileMb', 'removeLocalImages', 'unreadDays', 'unusedDays', 'volumes', 'writableVolumes'].map((key) => `wslContainers.${key}`), ['models']]);
});

critical('a setting that a look at WSL containers uses does not change meanwhile, and only their blocks are posted', async () => {
  const w = await World.open(WITH_VOLUME);
  w.containers = containers({ looks: { A25: IDLE_LOOK, A26: { kind: 'looking', distro: 'Ubuntu' }, A27: IDLE_LOOK } });
  const views = w.views.length;
  w.controller.wslContainersChanged();
  w.controller.wslContainersChanged();
  assert.deepEqual([w.views.length, w.wslcPosts.length], [views, 1]);
  await w.set('wslContainers.unusedDays', '60');
  assert.deepEqual([w.writes, /Nothing was saved\.$/.test(w.view().notice)], [[], true]);
  await w.set('wslContainers.unreadDays', '60');
  assert.deepEqual(w.writes, [['set', 'wslContainers.unreadDays', '60']], 'the look at images does not use it');
  w.containers = containers({ all: { kind: 'running', distro: 'Ubuntu', part: 'A25', since: 0, done: [], left: 2, stopping: false } });
  const { button } = w.view().wslc.find(({ id }) => id === 'all') ?? assert.fail();
  assert.deepEqual(button, { label: 'Stop after this part', enabled: true, stops: true });
  await w.controller.receive({ type: 'wslcStop' });
  assert.deepEqual(w.pressed, ['stop']);
});

critical('fewer patterns of files to keep, a volume more, and a trusted volume more are asked first', async () => {
  const w = await World.open((world) => { world.values.set('wslContainers.keepFiles', ['*mine*', '*.key']); });
  w.answer = () => false;
  await w.set('wslContainers.keepFiles', '*mine*');
  await w.set('wslContainers.volumes', 'models');
  await w.set('wslContainers.writableVolumes', 'models');
  assert.deepEqual([w.modals.length, w.writes], [3, []]);
  assert.match(w.modals[0]?.detail ?? '', /What no pattern of it names any more can be removed/);
  await w.set('wslContainers.keepFiles', '*mine*,*.key,*.lora');
  assert.deepEqual([w.modals.length, w.writes.length], [3, 1], 'one more pattern keeps more');
});

critical('a server shows nothing of WSL containers, in no part of the page', async () => {
  const w = await World.open((world) => { world.server = 'web-1'; world.containers = undefined; });
  const keys = w.view().parts.flatMap(({ rows }) => rows.map(({ key }) => key));
  assert.deepEqual([keys.filter((key) => /wslContainers|auto\.A2[567]/.test(key)), w.view().wslc, keys.includes('auto.A24')], [[], [], true]);
});

critical('the page: each button of WSL containers stands below its settings, waits for a typed value, and comes later too', async () => {
  const w = await World.open(WITH_VOLUME);
  const root = new Element('MAIN');
  const page = runPageScript(fs.readFileSync(path.join(EXTENSION_ROOT, 'media', 'settings.js'), 'utf8'), { settings: root });
  const view = structuredClone(w.view());
  page.message({ type: 'settings', view: { ...view, wslc: [] } });
  assert.equal(root.all('button[data-wslc-button]').length, 0);
  page.message({ type: 'wslc', blocks: view.wslc });
  const rows = root.one('table[data-settings="cleaning"]').children[0]?.children ?? assert.fail();
  const above = (id: string): unknown => rows[rows.findIndex((row) => row.all(`button[data-wslc-button="${id}"]`).length > 0) - 1]?.dataset.row;
  assert.deepEqual(['A25', 'A26', 'A27', 'all'].map(above), ['unusedDays', 'removeLocalImages', 'writableVolumes', 'startMachine'].map((key) => `wslContainers.${key}`));
  const button = (id: string): Element => root.one(`button[data-wslc-button="${id}"]`);
  const days = root.one('input[data-control="wslContainers.unreadDays"]');
  page.type(days, '9');
  assert.deepEqual(['A25', 'A26', 'A27', 'all'].map((id) => button(id).disabled), [false, false, true, true]);
  page.click(button('A27'));
  page.type(days, '30');
  page.click(button('A27'));
  assert.deepEqual(page.posted.at(-1), { type: 'wslc', id: 'A27', generation: view.generation });
  const running = containers({ all: { kind: 'running', distro: 'Ubuntu', part: 'A25', since: 0, done: [], left: 2, stopping: false } });
  page.type(days, '9');
  w.containers = running;
  page.message({ type: 'wslc', blocks: structuredClone(w.view().wslc) });
  page.click(button('all'));
  assert.deepEqual([page.posted.at(-1), days.value], [{ type: 'wslcStop' }, '9']);
});
