// Writes docs/help.md, the English help as one page for GitHub, from the page's own texts.
// Run `npm run -s compile` first, then `node scripts/help-doc.mjs`. `help.test.ts` refuses a file that is not current.
import { readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const { helpDocument } = createRequire(import.meta.url)(resolve(ROOT, 'out/help/markdown.js'));

writeFileSync(resolve(ROOT, '../docs/help.md'), helpDocument(JSON.parse(readFileSync(resolve(ROOT, 'media/help/en.json'), 'utf8'))));
