import type { InstallPrompt } from '../install/installFlow';
import type { Collector } from '../logDatabase/collector';
import type { Copier } from '../logDatabase/copier';
import type { StoreAnswer, StoreClient } from '../logDatabase/storeClient';
import { storeStatusOf, type StoreStatus } from '../logDatabase/storeStatus';
import { safeText } from '../panel/format';
import { sizeText } from '../text/format';

/**
 * What the buttons of the page "Log database" do with the database: each change asks first, then works, and ends with a line for
 * the page.
 * A path comes from VS Code's own dialogs or from the daemon's status, never from the page.
 */

export interface StoreActionsUi {
  readonly confirm: (prompt: InstallPrompt) => Promise<boolean>;
  /** VS Code's own dialogs; `undefined` when the person stopped. */
  readonly pickFolder: (title: string) => Promise<string | undefined>;
  readonly pickDatabase: (title: string) => Promise<string | undefined>;
}

export interface StoreActionsOptions {
  readonly collector: Pick<Collector, 'view' | 'refresh'>;
  readonly copier: Pick<Copier, 'view' | 'copy' | 'changing'>;
  readonly store: Pick<StoreClient, 'move' | 'discard' | 'merge' | 'share'>;
  readonly ui: StoreActionsUi;
  /** Says on the page what runs now. */
  readonly working: (what: string) => void;
}

/** How an action ended; where it is `undefined`, the person stopped, and there is nothing to say. */
export interface End {
  readonly good: boolean;
  readonly line: string;
}

export const bad = (line: string): End => ({ good: false, line });

function endOf(answer: StoreAnswer, good: string, problem: string): End {
  return 'body' in answer ? { good: true, line: good } : bad(`${problem}: ${safeText(answer.reason)}`);
}

const SHARING = 'This PC puts a copy of its log database there and builds one database from the parts of all PCs that use the folder. The files are not encrypted. They hold names of machines, folders and programs.';

export class StoreActions {
  constructor(private readonly options: StoreActionsOptions) {}

  status(): StoreStatus {
    return storeStatusOf(this.options.collector.view().database);
  }

  async move(): Promise<End | undefined> {
    const { exists, bytes } = this.status();
    const folder = await this.picked(exists, () => this.options.ui.pickFolder('The new folder of the log database'), (to) => ({
      message: `Move the database of ${sizeText(bytes)} to ${to}?`, detail: 'It is copied and checked first. The old files stay until you remove them.', confirm: 'Move',
    }));

    return folder === undefined ? undefined : this.moveTo(folder);
  }

  askToDiscard(): Promise<End | undefined> {
    return this.discard('Remove the old files of the log database?');
  }

  async restore(): Promise<End | undefined> {
    const file = await this.picked(true, () => this.options.ui.pickDatabase('The backup of the log database'), (from) => ({
      message: `Take the runs of ${from} into the log database?`, detail: 'Nothing that is there already is lost. A damaged database stays as an old file, and a new one starts from the backup.', confirm: 'Restore',
    }));

    return file === undefined ? undefined : endOf(await this.work('Taking the backup in…', () => this.options.store.merge(file)), 'The runs of the backup are in the database.', 'The backup was not taken in');
  }

  async choose(): Promise<End | undefined> {
    const folder = await this.picked(true, () => this.options.ui.pickFolder('The shared folder, for example on your NAS'), (to) => ({ message: `Share the log database in ${to}?`, detail: SHARING, confirm: 'Share and copy now' }));
    if (folder === undefined) {
      return undefined;
    }
    const shared = await this.share(folder);

    return 'body' in shared ? this.copy() : endOf(shared, '', 'The folder was not chosen');
  }

  async stopSharing(): Promise<End | undefined> {
    const folder = await this.picked(true, () => Promise.resolve(this.status().share?.folder), (from) => ({
      message: `Stop sharing in ${from}?`, detail: 'This PC copies nothing there any more. What is in the folder stays, and your database on this PC stays as it is.', confirm: 'Stop sharing',
    }));

    return folder === undefined ? undefined : endOf(await this.share(undefined), 'The sharing ended on this PC.', 'The sharing did not end');
  }

  async copy(): Promise<End> {
    this.options.working('Copying to the shared folder…');
    // The copier reads the status again itself.
    const answer = await this.options.copier.copy();
    const kept = 'body' in answer ? answer.body.notReplaced : undefined;

    return typeof kept === 'string' ? bad(`This PC's part is in the shared folder, but the shared database there is still the one before: ${safeText(kept)}`) : endOf(answer, 'The runs of this PC are in the shared folder.', 'The copy did not work');
  }

  /** What the person chose and then confirmed. */
  private async picked(possible: boolean, pick: () => Promise<string | undefined>, question: (path: string) => InstallPrompt): Promise<string | undefined> {
    const path = possible ? await pick() : undefined;

    return path !== undefined && await this.options.ui.confirm(question(path)) ? path : undefined;
  }

  private async work(what: string, run: () => Promise<StoreAnswer>): Promise<StoreAnswer> {
    this.options.working(what);
    const answer = await run();
    await this.options.collector.refresh();

    return answer;
  }

  private async moveTo(folder: string): Promise<End> {
    const moved = await this.work('Moving the database…', () => this.options.store.move(folder));
    if (!('body' in moved)) {
      return endOf(moved, '', 'The database was not moved');
    }
    this.options.working('');
    const line = `The database is in ${safeText(folder)} now.`;
    const { good, line: more } = await this.discard('Moved and checked. Remove the old files?') ?? { good: true, line: '' };

    return { good, line: `${line} ${more}`.trimEnd() };
  }

  /** The list is compared with the one that the question named right before; the daemon itself removes no file that holds more than the database in use. */
  private async discard(message: string): Promise<End | undefined> {
    const asked = this.status().old.join('\n');
    const detail = `The old files are still there:\n${asked}\n\nThe daemon checks first that the database in use has everything that they hold. Any other answer keeps them.`;
    if (asked === '' || !(await this.options.ui.confirm({ message, detail, confirm: 'Remove the old files' }))) {
      return undefined;
    }
    this.options.working('Removing the old files…');
    await this.options.collector.refresh();

    return this.status().old.join('\n') === asked
      ? endOf(await this.work('Removing the old files…', () => this.options.store.discard()), 'The old files are removed.', 'The old files were not removed')
      : bad('The list of old files changed meanwhile, so nothing was removed. Look at it again.');
  }

  /** A copy may have begun while the question was open, and it writes to the folder of before. */
  private async share(folder: string | undefined): Promise<StoreAnswer> {
    if (this.options.copier.view().copying) {
      return { kind: 'busy', reason: 'a copy to the folder is running; try again when it is done' };
    }
    return this.options.copier.changing(() => this.work('Changing the shared folder…', () => this.options.store.share(folder)));
  }
}
