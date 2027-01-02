import type { CleanupHost } from '../cleanup/cleanupHost';
import type { MachineChoice } from '../servers/machineChoice';
import type { ServerSessions } from '../servers/serverSessions';
import type { SettingsControllerOptions } from './settingsController';

/** The old build folders of the chosen machine. A look that began goes on with the host of the machine it began on. */
export function chosenBuildFolders(host: CleanupHost, sessions: ServerSessions, choice: Pick<MachineChoice, 'server'>): SettingsControllerOptions['buildFolders'] {
  const chosen = (): Pick<CleanupHost, 'buildFolders' | 'cleanBuildFolders' | 'forgetBuildFolders'> | undefined => {
    const server = choice.server();

    return server === undefined ? host : sessions.of(server.alias);
  };

  return {
    view: () => chosen()?.buildFolders(),
    clean: async (days, distro) => { await chosen()?.cleanBuildFolders(days, distro); },
    forget: () => { chosen()?.forgetBuildFolders(); },
  };
}

/** The WSL containers of this computer, while it is the chosen machine. A cleaning that runs goes on and can be stopped all the same. */
export function wslContainersHere(host: CleanupHost, choice: Pick<MachineChoice, 'server'>): SettingsControllerOptions['wslContainers'] {
  return {
    view: () => (choice.server() === undefined ? host.wslContainers() : undefined),
    clean: (id, shown, distro) => host.cleanWslContainers(id, shown, distro),
    stop: () => { host.stopWslContainers(); },
    forget: () => { host.forgetWslContainers(); },
  };
}
