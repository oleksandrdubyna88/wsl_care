import { CLEANING_SCENES } from './cleaningScenes';
import { DRAWN_SCENES } from './drawnScenes';
import { HELP_SCENES } from './helpScenes';
import { HISTORY_SCENES } from './historyScenes';
import { PAGE_SCENES } from './pageScenes';
import { SIDE_SCENES } from './sideScenes';
import type { Scene } from './stage';

/** Every picture of the help. */
export const SCENES: readonly Scene[] = [...SIDE_SCENES, ...PAGE_SCENES, ...HISTORY_SCENES, ...DRAWN_SCENES, ...CLEANING_SCENES, ...HELP_SCENES];
