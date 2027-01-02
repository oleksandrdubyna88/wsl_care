import { buildFoldersView, type BuildFoldersFacts, type BuildFoldersView } from '../../cleanup/buildFoldersView';
import { firstModal } from '../../cleanup/modalText';
import type { HeldPreview } from '../../root/rootOutcome';
import { question } from './stage';

/** The old build folders of the Settings page, with invented projects. */

const GB = 1e9;
const PROJECTS: readonly (readonly [name: string, gigabytes: number, day: string])[] = [['shop/Api', 6.1, '2026-11-02'], ['shop/Tests', 4.8, '2026-11-02'], ['mail/Templates', 4.1, '2026-10-20'], ['mail/Sender', 3.9, '2026-10-20'], ['search/Index', 3.2, '2026-09-14']];

const PREVIEW: HeldPreview = {
  target: { kind: 'default' }, distro: 'Ubuntu', ids: ['A24'], a4: undefined, takenAtMs: 0, productVersion: undefined,
  actions: [{
    id: 'A24', status: 'previewed', items: [], available: true, count: 120, bytes: 95 * GB, reason: '', what: 'bin and obj folders of .NET projects under ~/git, unchanged for 30 days, where every file is one a build writes again',
    basis: 'kept: 9 (4.0 GB) younger than the age limit, 3 (0.4 GB) holds a publish folder, which a build does not write again, 1 (0.2 GB) a process uses it',
    details: PROJECTS.map(([name, size, day]) => ({ kind: 'build output', name: `~/git/${name}`, bytes: size * GB, note: `last written ${day}` })),
  }],
};

/** What stands below the age. */
export function folders(facts: Partial<BuildFoldersFacts> = {}): BuildFoldersView {
  return buildFoldersView({ distro: 'Ubuntu', server: undefined, look: { kind: 'idle' }, running: undefined, entries: [], blocked: '', last: undefined, now: Date.parse('2027-01-15T11:10:00Z'), ...facts });
}

/** The question after the look. */
export function askedFolders(): string {
  const { message, detail, confirm } = firstModal(PREVIEW, false);

  return question(message, detail, [confirm, 'Cancel']);
}
