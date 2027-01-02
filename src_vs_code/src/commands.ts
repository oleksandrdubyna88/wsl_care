import * as vscode from 'vscode';

import type { PanelActions } from './panel/panelPart';

/** The palette commands that do what a button of a page does (`panel/commandButtons.ts` names the button of each). */
export function commandsOf(actions: PanelActions, refresh: () => void, showBuildFolders: () => void): vscode.Disposable[] {
  const commands: Readonly<Record<string, () => void>> = {
    'wslCare.refresh': refresh,
    'wslCare.openSettings': actions.openSettings,
    'wslCare.cleanBuildFolders': showBuildFolders,
    'wslCare.startWsl': () => { void actions.refresh({ startIfStopped: true }); },
    'wslCare.installDaemon': actions.installDaemon,
    'wslCare.startWindowsTime': actions.startWindowsTime,
    'wslCare.installWindowsTimeGuard': actions.installWindowsTimeGuard,
    'wslCare.removeWindowsTimeGuard': actions.removeWindowsTimeGuard,
    'wslCare.chooseArchiveFolder': actions.chooseArchiveFolder,
    'wslCare.stopArchiving': actions.stopArchiving,
    'wslCare.archiveNow': actions.archiveNow,
    'wslCare.stopRelays': actions.stopRelays,
    'wslCare.installWindowsWatchTask': actions.installWindowsWatchTask,
    'wslCare.installWindowsArchiveTask': actions.installWindowsArchiveTask,
    'wslCare.removeWindowsTasks': actions.removeWindowsTasks,
    'wslCare.runWindowsWatchTask': actions.runWindowsWatchTask,
    'wslCare.runWindowsArchiveTask': actions.runWindowsArchiveTask,
  };

  return Object.entries(commands).map(([id, run]) => vscode.commands.registerCommand(id, () => run()));
}
