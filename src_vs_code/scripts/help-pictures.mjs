#!/usr/bin/env node
/* global document */
/**
 * Takes the pictures and GIFs of the help page (media/help/*): the real pages of the extension — their own html, style and
 * script — in a headless Chromium, filled with the invented world of src/test/help/. Never a screen of a real machine.
 *
 *     npm run compile && npm run bundle && node scripts/help-pictures.mjs --tools <folder> [<picture> …]
 *
 * <folder> is any folder outside the repository with the tools. They are no dependencies of the extension: CI never takes pictures.
 *
 *     cd <folder> && npm install playwright-core gifenc pngjs && npx playwright-core install chromium-headless-shell
 *
 * HELP_BROWSER names another Chromium. The pictures have the clock of UTC and the dates of en-US, so they do not show where they were taken.
 * Without names every picture is taken, and a file of media/help that no scene makes is removed.
 */
import { mkdirSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const OUT = join(ROOT, 'media', 'help');
const args = process.argv.slice(2);
const at = args.indexOf('--tools');
if (at < 0) {
  console.error('help-pictures: --tools <folder with playwright-core, gifenc and pngjs> is needed');
  process.exit(2);
}
const [, tools] = args.splice(at, 2);
process.env.TZ = 'UTC';

function tool(name) {
  try {
    return createRequire(join(resolve(tools ?? ''), 'package.json'))(name);
  } catch {
    console.error(`help-pictures: ${name} is not in the tools folder — the first comment of this script says how to fill it`);
    process.exit(2);
  }
}

const { chromium } = tool('playwright-core');
const { PNG } = tool('pngjs');
const { GIFEncoder, quantize, applyPalette } = tool('gifenc');
const { SCENES } = createRequire(import.meta.url)(join(ROOT, 'out', 'test', 'help', 'scenes.js'));

const names = new Set(args);
const scenes = SCENES.filter((scene) => names.size === 0 || names.has(scene.name));
const SCALE = 1.5;

async function shot(page) {
  return page.screenshot({ type: 'png', animations: 'disabled' });
}

/** A PNG with at most 256 colours: a page has few, and the file is a third of the size. */
function small(png) {
  const { width, height, data } = PNG.sync.read(png);
  const palette = quantize(data, 256);
  const index = applyPalette(data, palette);
  const flat = Buffer.alloc(width * height * 4);
  index.forEach((colour, i) => { flat.set([...palette[colour], 255], i * 4); });

  return { width, height, index, palette, png: PNG.sync.write(Object.assign(new PNG({ width, height }), { data: flat }), { deflateLevel: 9, colorType: 2 }) };
}

function gif(frames) {
  const encoder = GIFEncoder();
  for (const { png, ms } of frames) {
    const { width, height, index, palette } = small(png);
    encoder.writeFrame(index, width, height, { palette, delay: ms });
  }
  encoder.finish();

  return Buffer.from(encoder.bytes());
}

mkdirSync(OUT, { recursive: true });
const browser = await chromium.launch({ executablePath: process.env.HELP_BROWSER || undefined });
const files = [];
const PAGES = 5;

async function take(scene) {
  const page = await browser.newPage({ viewport: { width: scene.width, height: 200 }, deviceScaleFactor: scene.frames.length > 1 ? 1.25 : SCALE, timezoneId: 'UTC', locale: 'en-US' });
  page.on('pageerror', (error) => { throw new Error(`${scene.name}: ${error.message}`); });
  const taken = [];
  // Every frame of a GIF has the size of the highest one.
  const htmls = scene.frames.map((frame) => frame.html(join(ROOT, 'media'), (file) => readFileSync(join(ROOT, 'media', file), 'utf8')));
  let height = 0;
  for (const html of htmls) {
    await page.setContent(html);
    height = Math.max(height, await page.evaluate(() => Math.ceil(document.querySelector('.stage').getBoundingClientRect().height)));
  }
  await page.setViewportSize({ width: scene.width, height });
  for (const [i, html] of htmls.entries()) {
    await page.setContent(html);
    taken.push({ png: await shot(page), ms: scene.frames[i].ms ?? 1800 });
  }
  await page.close();
  const file = `${scene.name}.${taken.length > 1 ? 'gif' : 'png'}`;
  writeFileSync(join(OUT, file), taken.length > 1 ? gif(taken) : small(taken[0].png).png);
  files.push(file);
  console.log(`${file}  ${scene.width}×${height}  ${Math.round(statSync(join(OUT, file)).size / 1024)} KB`);
}

const waiting = [...scenes];
await Promise.all(Array.from({ length: PAGES }, async () => {
  for (let scene = waiting.shift(); scene !== undefined; scene = waiting.shift()) {
    await take(scene);
  }
}));
await browser.close();
if (names.size === 0) {
  readdirSync(OUT).filter((file) => /\.(png|gif)$/.test(file) && !files.includes(file)).forEach((file) => { rmSync(join(OUT, file)); console.log(`removed ${file}`); });
}
