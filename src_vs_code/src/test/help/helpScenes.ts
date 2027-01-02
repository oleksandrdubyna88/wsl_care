import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { helpView } from '../../help/helpView';
import type { HelpTexts } from '../../help/catalog';
import { pageFrame, tabHead, type Scene } from './stage';

const texts = JSON.parse(readFileSync(resolve(__dirname, '../../../media/help/en.json'), 'utf8')) as HelpTexts;

/** The last article, with its buttons, without the long list of errors. */
export const HELP_SCENES: readonly Scene[] = [
  { name: 'ask-ai', width: 900, frames: [pageFrame('help', [{ type: 'help', view: helpView({ texts, language: 'en', open: 'ask-ai' }, (file) => file) }], { head: tabHead('AI OS Care — Help'), without: ['figure', 'section:nth-of-type(2)', 'section:nth-of-type(2)', 'section:nth-of-type(2)', '[data-case]:nth-of-type(n+4)'] })] },
];
