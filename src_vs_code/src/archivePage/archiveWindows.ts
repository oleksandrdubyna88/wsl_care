import type { WindowsCareClient } from '../client/WindowsCareClient';
import type { TasksHost } from '../windowsTasks/tasksHost';
import type { ArchiveWindows } from './archiveController';

/**
 * The Windows side of the Archive page on the extension's own parts. The two reads name no source, so they are asked of the client's
 * default, the BUNDLED exe; only the Windows tasks' host asks the STAGED copy. `archiveSides.ts` says why.
 */
export function archiveWindowsOf(client: Pick<WindowsCareClient, 'read'>, tasks: Pick<TasksHost, 'state' | 'refresh'>, log: (line: string) => void): ArchiveWindows {
  return {
    read: (request) => client.read(request),
    copy: () => tasks.state().copy,
    probe: () => { tasks.refresh().catch((error: unknown) => { log(`archive page: the look at the staged copy failed: ${String(error)}`); }); },
  };
}
