import type { TempGroup, TempPreview } from '../../client/tempPreview';
import { PS51_ENGINE } from '../support/engines';
import { buildCleaningView } from '../../windowsCleaningPage/cleaningViewModel';
import { runCleanupPrompt } from '../../windowsTasks/cleanupPrompts';
import { pageFrame, question, tabHead, type Scene } from './stage';
import { NEWEST } from './world';

/** The page "Cleaning on Windows", with an invented temp folder. */

const TEMP = 'C:\\Users\\user\\AppData\\Local\\Temp';
const NOW = Date.parse('2027-01-15T11:10:00Z');
const DRY = { dryRun: true, setting: true, week: 'running', until: '2027-01-20T09:00:00Z', reason: '' };

function group(pattern: string, count: number, bytes: number, names: readonly string[], verdict: TempGroup['verdict'] = 'eligible'): TempGroup {
  return { verdict, pattern, count, bytes, paths: names.map((name) => `${TEMP}\\${name}`), more: count - names.length };
}

const PREVIEW: TempPreview = {
  folder: TEMP, refusal: '', observeOnly: false, olderThanDays: 7, dry: DRY, bytes: 1_842_300_416, limited: false,
  counts: { eligible: 212, young: 64, unknown: 0, changed: 0, deferred: 0, total: 316 },
  excluded: [{ reason: 'the folder Claude Code keeps under the temp directory - never cleaned', count: 1 }, { reason: 'a git working folder - never deleted', count: 8 }],
  groups: [
    group('coai-*', 148, 1_204_112_384, ['coai-1a2b', 'coai-3c4d', 'coai-5e6f']), group('git-commit-*', 64, 638_188_032, ['git-commit-7a8b', 'git-commit-9c0d', 'git-commit-1e2f']),
    group('mytool-*', 31, 52_428_800, ['mytool-01'], 'wouldBeEligible'),
  ],
  notShown: { eligible: 0, wouldBeEligible: 0 },
};

const ANSWER = { task: 'cleanup', taskPath: '', registrable: true, reason: '', userSid: '', command: '', digest: '', version: NEWEST, numbers: [], executionTimeLimitMinutes: 310, summary: [], xml: '' } as const;
const LAST = { kind: 'ran', utc: '2027-01-15T09:30:00Z', result: 0 } as const;

const VIEW = buildCleaningView({
  row: { kind: 'installed', lastRun: LAST }, lastRun: LAST,
  record: { kind: 'found', record: { line: { runId: 'a', trigger: 'timer', startedAt: LAST.utc, outcome: 'completed', freedBytes: 0, actions: [] } as never, action: { id: 'A23', status: 'dryRun', count: 0, freedBytes: 0 } as never, listed: 0, reason: '' } },
  copy: { kind: 'staged', digest: '', renders: { cleanup: { kind: 'registrable', answer: { ...ANSWER, dry: DRY } } } },
  settings: { names: ['coai-*', 'wsl-care-test-*', 'stage-*', 'mindex-*', 'git-commit-*', 'docrag-*', 'bge-seed-*'], olderThanDays: 7, firstDays: 7, on: true, perRun: 5000, listed: 20, broken: false },
  look: { kind: 'done', atUtcMs: NOW, result: { kind: 'looked', preview: PREVIEW } }, held: false, program: 'C:\\Users\\user\\.vscode\\extensions\\ai-os-care\\bin\\wsl-care.exe', now: NOW,
});

const HEAD = tabHead('AI OS Care — Cleaning on Windows');

function asked(): string {
  const { message, detail, confirm } = runCleanupPrompt({ kind: 'deletes', preview: PREVIEW }, PS51_ENGINE, NOW);

  return `<div style="height:520px"></div>${question(message, detail, [confirm, 'Cancel'])}`;
}

export const CLEANING_SCENES: readonly Scene[] = [
  { name: 'windows-temp', width: 900, frames: [pageFrame('windowsCleaning', [{ type: 'windowsCleaning', view: VIEW }], { head: HEAD, press: ['button[data-group]'] })] },
  { name: 'windows-temp-question', width: 900, frames: [pageFrame('windowsCleaning', [], { head: HEAD, over: asked() })] },
];
