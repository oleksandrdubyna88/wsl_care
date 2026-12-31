import assert from 'node:assert/strict';

import { CleanupHost } from '../cleanup/cleanupHost';
import { newCleanRecorder, recordingCleanUi } from '../cleanup/cleanRecorder';
import type { HandOffOutcome } from '../root/rootOutcome';
import { OutcomeStore } from '../state/outcomeStore';
import { ManualTimers, MapStore } from './support/memento';
import { answered, headBody } from './support/outcomes';
import { DEFAULT_TARGET } from '../wsl/distroTarget';
import { critical } from './support/suites';

/**
 * The ONE road every notification takes is sanitised for the notification's markdown: a daemon string cannot become a
 * clickable `command:` link.
 */

const LINK = '[open me](command:workbench.action.reloadWindow)';
const BRACKET_PAREN = String.fromCharCode(93, 40);

function hostWith(runFullCheck: () => Promise<HandOffOutcome>) {
  const recorder = newCleanRecorder();
  recorder.answer = true;
  const outcomes = new OutcomeStore();
  outcomes.set('status', answered('status', headBody('status')));
  outcomes.set('preview', answered('preview', headBody('preview')));
  const never = (): Promise<never> => Promise.reject(new Error('not asked in this test'));
  const host = new CleanupHost({
    durable: new MapStore(),
    controller: { preview: never, previewRestore: never, confirm: never, stop: never, runFullCheck },
    read: never, outcomes, askStatus: () => Promise.resolve(answered('status', headBody('status'))), refreshPanel: () => Promise.resolve(),
    focused: () => true, ui: recordingCleanUi(recorder), timers: new ManualTimers(), now: () => 0, wallNow: () => Date.parse('2026-10-05T10:00:00.000Z'),
    log: () => undefined,
  });
  return { host, recorder };
}

critical('A1: a refusal whose daemon message carries a command link reaches the notification WITHOUT the link (the one road)', async () => {
  const { host, recorder } = hostWith(() => Promise.resolve({ kind: 'busy', messages: [`wsl-care: busy ${LINK}`], running: undefined }));
  await host.runFullCheck(DEFAULT_TARGET);
  const sentences = recorder.notices.map((n) => n.sentence);
  assert.ok(sentences.length > 0);
  assert.ok(sentences.every((s) => !s.includes(BRACKET_PAREN)), JSON.stringify(sentences));
  assert.ok(sentences.some((s) => s.includes('open me')), 'the words are still there');
});
