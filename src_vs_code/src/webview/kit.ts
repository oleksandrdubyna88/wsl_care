import { createTabs } from '@oleksandrdubyna88/vscode-webview-kit/components';

/**
 * The parts of the webview kit that the pages use, bundled to `dist/kit/kit.js` (scripts/bundle-entries.json). The page scripts in
 * `media/` are no modules, so they find it on `globalThis`. Its styles are `dist/kit/kit.css`.
 */
Object.assign(globalThis, { wslCareKit: { createTabs } });
