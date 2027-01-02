import type { ViewLevel } from '../shared/viewLevel';
import type { CleaningMessage } from './cleaningMessages';

/** What the host posts to the page "Cleaning on Windows" (`media/windowsCleaning.js`): plain strings, booleans and arrays. */

export interface CleaningLine {
  readonly text: string;
  readonly level: ViewLevel;
}

export interface CleaningButton {
  readonly id: Extract<CleaningMessage, 'look' | 'install' | 'run' | 'remove'>;
  readonly label: string;
  readonly enabled: boolean;
}

/** The entries of one pattern: a line that opens to the first paths. */
export interface CleaningGroup {
  readonly id: string;
  readonly title: string;
  readonly paths: readonly string[];
  /** "and 898 more", or `''`. */
  readonly more: string;
}

export interface CleaningList {
  readonly title: string;
  readonly groups: readonly CleaningGroup[];
  /** The groups that the program left out of its answer, or `''`. */
  readonly more: string;
}

export interface CleaningView {
  readonly what: string;
  readonly rule: CleaningLine;
  readonly lines: readonly CleaningLine[];
  /** A command for the person, with the sentence above it; the extension never runs it. */
  readonly command: { readonly why: string; readonly text: string } | undefined;
  readonly buttons: readonly CleaningButton[];
  /** Where the last look was made, or `''`. */
  readonly folder: string;
  readonly lists: readonly CleaningList[];
  /** What stays and why, as one line, or `''`. */
  readonly stays: string;
}
