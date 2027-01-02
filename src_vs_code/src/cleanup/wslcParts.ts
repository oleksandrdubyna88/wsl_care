import type { HeldPreview, PreviewedAction, ShownFile, ShownImage, ShownVolume, TickList } from '../root/rootOutcome';
import { minuteOf, sizeText } from '../text/format';
import { safeText } from '../text/safeText';
import type { LookRequest, Told } from './lookAndClean';
import type { Modal } from './modalText';
import type { PickList, PickRow } from './pickList';
import { plural } from './runWords';

/**
 * The three cleanups of WSL containers, as the Settings page and its questions name them: what a preview found, the list with the boxes
 * and the question before anything goes. The warnings are the daemon's own sentences. Pure.
 */

/** In the order in which *Look and clean all three…* runs them: a container that goes can free an image, never the other way. */
export const WSLC_IDS = ['A25', 'A26', 'A27'] as const;

export type WslcId = (typeof WSLC_IDS)[number];

export const VOLUMES_KEY = 'wslContainers.volumes';
const LOCAL_KEY = 'wslContainers.removeLocalImages';

/** The settings that say what each cleanup may take. They must still be the same after the yes. */
export const WSLC_SETTINGS: { readonly [K in WslcId]: readonly string[] } = {
  A25: ['wslContainers.unusedDays'],
  A26: ['wslContainers.unusedDays', LOCAL_KEY],
  A27: ['wslContainers.unreadDays', VOLUMES_KEY, 'wslContainers.keepFiles', 'wslContainers.minFileMb', 'wslContainers.writableVolumes', 'wslContainers.maxFiles'],
};

export const PART_TITLES: { readonly [K in WslcId]: string } = { A25: 'Stopped containers', A26: 'Images', A27: 'Files in volumes' };

/** The one box of the containers: the daemon takes no list of them, it judges them afresh. */
export const CONTAINERS = 'containers';

const NAME_MAX = 200;
const TEXT_MAX = 600;
/** A question names at most this many of a part, the largest first. */
const NAMED = 10;

const NOTHING: { readonly [K in WslcId]: string } = {
  A25: 'Nothing to clean: no stopped container is old enough.',
  A26: 'Nothing to clean: no image is old enough.',
  A27: 'Nothing to clean: no file in the named volumes is old enough and large enough.',
};

/** What a preview found, ready for the list and the question. */
export interface Part {
  readonly id: WslcId;
  readonly held: HeldPreview;
  /** What the person ticked; for the containers all or nothing. */
  readonly ticked: readonly string[];
}

function actionOf({ actions }: HeldPreview, id: WslcId): PreviewedAction | undefined {
  return actions.find((action) => action.id === id);
}

const NO_TICKS: TickList = { images: [], files: [], volumes: [], truncated: false };

function ticksOf({ ticks }: HeldPreview): TickList {
  return ticks ?? NO_TICKS;
}

/** VS Code draws `$(name)` in a label as a picture, which would hide a part of a name. */
function named(name: string): string {
  return safeText(name, NAME_MAX).split('$(').join('$ (');
}

function failed(reason: string): Told {
  return { lines: [`Looking did not work: ${safeText(reason || 'the daemon did not say what it found', TEXT_MAX)}. Nothing was removed.`], level: 'error', again: true };
}

/** "What stays: 25 used not long ago, 8 built here." — or nothing. */
function staysLine({ basis }: PreviewedAction): readonly string[] {
  const kept = /(?:^|; )kept: (.+)$/.exec(basis ?? '')?.[1];

  return kept === undefined ? [] : [`What stays: ${safeText(kept, TEXT_MAX)}.`];
}

/** Whether the daemon listed what a confirm can name. It takes no list of containers. */
function isListed(id: WslcId, held: HeldPreview): boolean {
  const { images, files } = ticksOf(held);

  return id === 'A25' || images.length + files.length > 0;
}

/** Whether the person may be asked about `held`, or what the look ended with. */
export function judgedPart(id: WslcId, held: HeldPreview): Told | undefined {
  const action = actionOf(held, id);

  return action === undefined ? failed('') : judgedAction(id, held, action);
}

function judgedAction(id: WslcId, held: HeldPreview, action: PreviewedAction): Told | undefined {
  if (!action.available) {
    return failed(action.reason);
  }

  return action.count === 0 ? { lines: [NOTHING[id], ...staysLine(action)], level: 'info', again: true } : askable(id, held, action);
}

/** A reason beside something to remove is a refusal: the run would not remove it. */
function askable(id: WslcId, held: HeldPreview, action: PreviewedAction): Told | undefined {
  return action.reason === '' && isListed(id, held) ? undefined : failed(action.reason);
}

export function movedSettings(read: boolean): Told {
  return read
    ? { lines: ['The settings are not the ones that the page shows any more. Nothing was removed. Press Read again, and look at them before you clean.'], level: 'warn', again: false }
    : { lines: ['The settings could not be read again, so nothing was removed.'], level: 'warn', again: true };
}

export const NOTHING_TICKED: Told = { lines: ['Nothing was ticked, so nothing was removed.'], level: 'info', again: true };

function total(entries: readonly { readonly bytes: number }[]): string {
  return sizeText(entries.reduce((sum, { bytes }) => sum + bytes, 0));
}

function dayOf(instant: string): string {
  return minuteOf(instant).slice(0, 10);
}

function countOf(held: HeldPreview): number {
  return actionOf(held, 'A25')?.count ?? 0;
}

function containerNames(held: HeldPreview): readonly string[] {
  return (actionOf(held, 'A25')?.details ?? []).map(({ name, note }) => `${named(name)} — ${safeText(note, NAME_MAX)}`);
}

/** `known`: what the daemon knows to be unused is ticked from the start. Only *all three* does that. */
type Rows = (held: HeldPreview, known: boolean) => readonly PickRow[];

function containerRows(held: HeldPreview, known: boolean): readonly PickRow[] {
  const count = countOf(held);

  return [
    { kind: 'heading', label: PART_TITLES.A25 },
    { kind: 'line', id: CONTAINERS, label: plural(count, 'stopped container'), description: 'all or none; the size is not known', detail: (actionOf(held, 'A25')?.items ?? []).map(named).join(', '), ticked: known },
  ];
}

function useOf({ lastKnownUse, watched }: ShownImage): string {
  return watched ? `last used ${dayOf(lastKnownUse)}` : `last known use ${dayOf(lastKnownUse)}, a later one is possible`;
}

/** A warning beside what it is about, or no second line at all. */
function warned(warning: string): { readonly detail?: string } {
  return warning === '' ? {} : { detail: safeText(warning, TEXT_MAX) };
}

function imageWarning(images: readonly ShownImage[]): string {
  const unsure = images.filter(({ watched }) => !watched).length;

  return unsure === 0 ? '' : `It is not known whether ${unsure} of these ${plural(images.length, 'image')} ${unsure === 1 ? 'was' : 'were'} used later, because not every container of that time was seen. Remove only images that you know you do not need.`;
}

function imageRows(held: HeldPreview, known: boolean): readonly PickRow[] {
  const { images } = ticksOf(held);

  return [
    { kind: 'heading', label: `${PART_TITLES.A26}: ${images.length}, ${total(images)}` },
    { kind: 'all', id: 'all:images', label: 'All images', ...warned(imageWarning(images)), covers: images.map(({ key }) => key) },
    ...images.map((image): PickRow => ({ kind: 'line', id: image.key, label: named(image.name), description: `${sizeText(image.bytes)}, ${useOf(image)}`, ticked: known && image.watched })),
  ];
}

function volumeRows(volume: ShownVolume, files: readonly ShownFile[], known: boolean): readonly PickRow[] {
  const ticked = [known, volume.known, volume.warning === ''].every(Boolean);

  return [
    { kind: 'heading', label: `Volume ${named(volume.name)}: ${plural(files.length, 'file')}, ${total(files)}` },
    { kind: 'all', id: `all:volume:${volume.name}`, label: `All files of ${named(volume.name)}`, ...warned(volume.warning), covers: files.map(({ key }) => key) },
    ...files.map((file): PickRow => ({ kind: 'line', id: file.key, label: named(file.path), description: `${sizeText(file.bytes)}, last recorded read ${dayOf(file.lastRecordedRead)}`, ticked })),
  ];
}

interface VolumeFiles {
  readonly volume: ShownVolume;
  readonly files: readonly ShownFile[];
}

function byVolume({ volumes, files }: TickList): readonly VolumeFiles[] {
  return volumes.map((volume) => ({ volume, files: files.filter((file) => file.volume === volume.name) })).filter((group) => group.files.length > 0);
}

function fileRows(held: HeldPreview, known: boolean): readonly PickRow[] {
  const ticks = ticksOf(held);
  const groups = byVolume(ticks);
  const whole: readonly PickRow[] = groups.length < 2 ? [] : [
    { kind: 'heading', label: `${PART_TITLES.A27}: ${ticks.files.length}, ${total(ticks.files)}` },
    { kind: 'all', id: 'all:files', label: `All files in ${groups.length} volumes`, covers: ticks.files.map(({ key }) => key) },
  ];

  return [...whole, ...groups.flatMap(({ volume, files }) => volumeRows(volume, files, known))];
}

const ROWS: { readonly [K in WslcId]: Rows } = { A25: containerRows, A26: imageRows, A27: fileRows };

const FEWER = ' Not everything fits in this list: clean again for the rest.';

function placeholder(parts: readonly Omit<Part, 'ticked'>[], words: string): string {
  return `${words}${parts.some(({ held }) => ticksOf(held).truncated) ? FEWER : ''}`;
}

/** The list of one cleanup. Nothing is ticked in it. */
export function partList(id: 'A26' | 'A27', held: HeldPreview): PickList {
  return { title: id === 'A26' ? 'Images of WSL containers' : 'Files in volumes of WSL containers', placeholder: placeholder([{ id, held }], 'Tick what may go. Type to filter.'), rows: ROWS[id](held, false) };
}

/** The list of all three: what is known to be unused is ticked. */
export function wholeList(parts: readonly Omit<Part, 'ticked'>[]): PickList {
  return { title: 'Clean WSL containers', placeholder: placeholder(parts, 'What is known to be unused is ticked. Tick or untick what may go.'), rows: parts.flatMap(({ id, held }) => ROWS[id](held, true)) };
}

/** The parts of which something is ticked, each with its own keys. */
export function tickedParts(parts: readonly Omit<Part, 'ticked'>[], ids: readonly string[]): readonly Part[] {
  return parts.map((part) => {
    const own = new Set<string>(part.id === 'A25' ? [CONTAINERS] : [...ticksOf(part.held).images, ...ticksOf(part.held).files].map(({ key }) => key));

    return { ...part, ticked: ids.filter((id) => own.has(id)) };
  }).filter(({ ticked }) => ticked.length > 0);
}

/** What of a part goes, in words. */
interface Going {
  readonly what: string;
  readonly bytes: number;
  readonly lines: readonly string[];
}

function bullets(names: readonly string[], count: number): readonly string[] {
  const shown = names.slice(0, NAMED).map((name) => `  • ${name}`);

  return count > shown.length ? [...shown, `  … and ${count - shown.length} more`] : shown;
}

function largest<T extends { readonly bytes: number }>(entries: readonly T[], name: (entry: T) => string): readonly string[] {
  return bullets([...entries].sort((a, b) => b.bytes - a.bytes).map((entry) => `${name(entry)} — ${sizeText(entry.bytes)}`), entries.length);
}

function bytesOf(entries: readonly { readonly bytes: number }[]): number {
  return entries.reduce((sum, { bytes }) => sum + bytes, 0);
}

function goingContainers({ held }: Part): Going {
  const count = countOf(held);

  return {
    what: plural(count, 'stopped container'), bytes: 0,
    lines: [...bullets(containerNames(held), count), 'Files that exist only inside a container are lost. Volumes stay.', 'Cleaning looks again: it may also remove other containers that are old enough then, and it keeps what runs again.'],
  };
}

function goingImages({ held, ticked }: Part, built: boolean): Going {
  const images = ticksOf(held).images.filter(({ key }) => ticked.includes(key));
  const local = built ? ['An image that was built here may exist nowhere else.'] : [];

  return {
    what: plural(images.length, 'image'), bytes: bytesOf(images),
    lines: [...largest(images, ({ name }) => named(name)), ...[imageWarning(images)].filter(Boolean), 'An image must be downloaded again before it can be used.', ...local],
  };
}

function goingFiles({ held, ticked }: Part): Going {
  const ticks = ticksOf(held);
  const files = ticks.files.filter(({ key }) => ticked.includes(key));
  const volumes = byVolume({ ...ticks, files });

  return {
    what: `${plural(files.length, 'file')} from ${plural(volumes.length, 'volume')}`, bytes: bytesOf(files),
    lines: [...largest(files, ({ volume, path }) => `${named(volume)}: ${named(path)}`), ...volumes.map(({ volume }) => safeText(volume.warning, TEXT_MAX)).filter(Boolean), 'A removed file can not be brought back. Remove only what exists elsewhere too, or what you do not need.'],
  };
}

const GOING: { readonly [K in WslcId]: (part: Part, built: boolean) => Going } = { A25: goingContainers, A26: goingImages, A27: goingFiles };

const LISTED_ONLY = 'Only what you ticked is removed, and each is looked at again just before.';
const LATER = 'Images that only these containers used stay this time. Look again afterwards.';
const TAIL = ['The space becomes free inside the disk of the WSL containers. The file of that disk on the Windows drive stays as large as it is until it is compacted.', 'This removes also while the timer only counts.'];

function sized({ what, bytes }: Going): string {
  return bytes === 0 ? what : `${what}, ${sizeText(bytes)}`;
}

function joined(words: readonly string[]): string {
  return words.length < 2 ? words.join('') : `${words.slice(0, -1).join(', ')} and ${words.at(-1) ?? ''}`;
}

function bindingLines(ids: readonly WslcId[]): readonly string[] {
  const [containers, lists] = [ids.includes('A25'), ids.some((id) => id !== 'A25')];

  return [...(lists ? [LISTED_ONLY] : []), ...(containers && ids.includes('A26') ? [LATER] : [])];
}

/** The question before `parts` go; `notes` says what the look could not show. */
export function wslcModal(parts: readonly Part[], { shown }: LookRequest, notes: readonly string[] = []): Modal {
  const goings = parts.map((part) => GOING[part.id](part, shown[LOCAL_KEY] === true));
  const blocks = goings.map((going) => [`${sized(going)}:`, ...going.lines].join('\n'));
  const ends = [...bindingLines(parts.map(({ id }) => id)), ...TAIL];

  return { message: `WSL containers: remove ${joined(goings.map(({ what }) => what))}${totalText(goings)}?`, detail: [...blocks, ...[notes.join('\n')].filter(Boolean), ends.join('\n')].join('\n\n'), confirm: 'Remove' };
}

function totalText(goings: readonly Going[]): string {
  const bytes = bytesOf(goings);

  return bytes === 0 || goings.length < 2 ? '' : ` (${sizeText(bytes)})`;
}
