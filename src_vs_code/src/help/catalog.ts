/**
 * The articles of the help: their order, their pictures and the shape of their texts. The texts are media/help/<language>.json, read when
 * the page opens, so five languages do not load with every start of VS Code; `help.test.ts` refuses one that lacks an article or a part. Pure.
 */

/** The groups in the order in which a person needs them; inside a group the first article is the one to read first. */
export const GROUPS = {
  start: ['start', 'panel', 'dry-run', 'machines', 'updates', 'servers'],
  cleaning: ['check', 'clean', 'clean-stuck', 'cleanups', 'build-folders', 'wsl-containers', 'programs'],
  seeing: ['logs-now', 'logs-history', 'memory', 'disk', 'containers', 'health'],
  logDatabase: ['log-database', 'shared-folder'],
  settings: ['settings-page', 'settings-ignored', 'settings-vscode'],
  windows: ['windows-time', 'gpu', 'windows-tasks', 'windows-temp'],
  agents: ['ai-agents', 'archive', 'archive-restore', 'busy'],
  more: ['terminal', 'worktrees', 'program-logs', 'safety', 'uninstall', 'ask-ai'],
} as const;

export type GroupId = keyof typeof GROUPS;
export type ArticleId = (typeof GROUPS)[GroupId][number];

/** One thing that goes wrong: what the person sees, why, and what to do. `see` quotes the product, so it is found by its text. */
export interface HelpCase {
  readonly see: string;
  readonly why: string;
  readonly act: string;
}

/** Every article has the same parts, so a reader knows where to look. */
export interface HelpBody {
  readonly title: string;
  readonly what: string;
  readonly why: string;
  readonly setup: string;
  readonly use: string;
  readonly cases: readonly HelpCase[];
  /** What each picture of the article shows, in the order of `PICTURES`. */
  readonly pictures: readonly string[];
}

/** The words of the page itself. */
export interface HelpWords {
  readonly help: string;
  readonly search: string;
  readonly nothing: string;
  readonly contents: string;
  readonly language: string;
  readonly copy: string;
  readonly copyAll: string;
  readonly copied: string;
  readonly what: string;
  readonly why: string;
  readonly setup: string;
  readonly use: string;
  readonly cases: string;
  readonly see: string;
  readonly cause: string;
  readonly act: string;
}

export interface HelpTexts {
  readonly words: HelpWords;
  readonly groups: Readonly<Record<GroupId, string>>;
  readonly articles: Readonly<Record<ArticleId, HelpBody>>;
}

export const LANGUAGES = { en: 'English', ru: 'Русский', uk: 'Українська', de: 'Deutsch', es: 'Español' } as const;
export type Language = keyof typeof LANGUAGES;

/** The files of media/help that each article shows (scripts/help-pictures.mjs makes them). */
export const PICTURES: Readonly<Record<ArticleId, readonly string[]>> = {
  start: ['start.gif'], panel: ['panel.png', 'status-bar.png'], 'dry-run': ['dry-run.png'], machines: ['machines.gif'], updates: ['updates.png'], servers: ['servers.png'],
  check: ['check.gif'], clean: ['clean.gif'], 'clean-stuck': ['clean-stuck.png'], cleanups: ['cleanups.png'], 'build-folders': ['build-folders.gif'], 'wsl-containers': ['wsl-containers.gif'], programs: ['programs.png'],
  'logs-now': ['logs-now.png'], 'logs-history': ['logs-history.gif', 'logs-windows.png'], memory: ['memory.png'], disk: ['disk.png'], containers: ['containers.png'], health: ['health.png'],
  'log-database': ['log-database.png'], 'shared-folder': ['shared-folder.gif'],
  'settings-page': ['settings-page.gif'], 'settings-ignored': ['settings-ignored.png'], 'settings-vscode': ['settings-vscode.png'],
  'windows-time': ['windows-time.png'], gpu: ['gpu.png'], 'windows-tasks': ['windows-tasks.png'], 'windows-temp': ['windows-temp.png'],
  'ai-agents': ['ai-agents.png'], archive: ['archive.png'], 'archive-restore': ['archive-restore.gif', 'archive-windows.png'], busy: ['busy.png'],
  terminal: ['terminal.png'], worktrees: ['worktrees.png'], 'program-logs': ['program-logs.png'], safety: ['safety.png'], uninstall: ['uninstall.png'], 'ask-ai': ['ask-ai.png'],
};

export const ARTICLE_IDS: readonly ArticleId[] = Object.values(GROUPS).flat();

export function articleIdOf(value: unknown): ArticleId | undefined {
  return ARTICLE_IDS.find((id) => id === value);
}

export function languageOf(value: unknown): Language | undefined {
  return typeof value === 'string' && Object.hasOwn(LANGUAGES, value) ? (value as Language) : undefined;
}

/** The language of the setting; for `auto` VS Code's own one ("pt-br" → "pt"), and English when the help does not have it. */
export function chosenLanguage(setting: unknown, editor: string): Language {
  return languageOf(setting) ?? languageOf(editor.split('-')[0]?.toLowerCase()) ?? 'en';
}
