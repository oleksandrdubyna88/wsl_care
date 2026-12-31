import * as vscode from 'vscode';

import type { InstallDeps, InstallMachine, InstallPrompt, TerminalSpec } from './installFlow';

/**
 * The VS Code surfaces of an installation: the question, the terminal, and the question for a server's name. In Test mode a RECORDER
 * stands in for all of them: a real terminal would start the real `wsl.exe` or `ssh.exe`, which no test may do.
 */

export type InstallUi = Pick<InstallDeps<InstallMachine>, 'confirm' | 'run'> & { readonly askServer: (problem: (text: string) => string | undefined) => Promise<string | undefined> };

export interface InstallRecorder {
  readonly prompts: InstallPrompt[];
  readonly terminals: TerminalSpec[];
  /** How the recorded question is answered. */
  answer: boolean;
}

export function newInstallRecorder(): InstallRecorder {
  return { prompts: [], terminals: [], answer: false };
}

function ended(terminal: vscode.Terminal): Promise<number | undefined> {
  return new Promise((resolve) => {
    const listener = vscode.window.onDidCloseTerminal((closed) => {
      if (closed === terminal) {
        listener.dispose();
        resolve(closed.exitStatus?.code);
      }
    });
  });
}

function realUi(): InstallUi {
  return {
    confirm: async (prompt) => (await vscode.window.showWarningMessage(prompt.message, { modal: true, detail: prompt.detail }, prompt.confirm)) === prompt.confirm,
    run: (spec) => {
      const terminal = vscode.window.createTerminal({ name: spec.name, shellPath: spec.shellPath, shellArgs: [...spec.shellArgs], env: { ...spec.env }, isTransient: true });
      terminal.show();

      return ended(terminal);
    },
    askServer: async (problem) => vscode.window.showInputBox({ title: 'Add another server', prompt: 'The Host name of the server in your SSH configuration', validateInput: (text) => problem(text) }),
  };
}

function recordingUi(recorder: InstallRecorder): InstallUi {
  return {
    confirm: (prompt) => { recorder.prompts.push(prompt); return Promise.resolve(recorder.answer); },
    run: (spec) => { recorder.terminals.push(spec); return Promise.resolve(undefined); },
    askServer: () => Promise.resolve(undefined),
  };
}

export function installUiFor(isTestMode: boolean, recorder: InstallRecorder): InstallUi {
  return isTestMode ? recordingUi(recorder) : realUi();
}
