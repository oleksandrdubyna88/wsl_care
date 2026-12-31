// The linter, ported from dew_flow_vscode_kit's eslint.config.mjs (itself cut from ConnectOtherAIs'), plus this
// extension's own boundaries: there is no old code here to forgive, so no suppressions file.
//
// Type-aware on purpose: `no-floating-promises` cannot be had from a syntax-only config. `typescript-eslint` accepts
// `typescript >=4.8.4 <6.1.0`, which is why `typescript` is pinned to 6.0.3 exactly — TypeScript 7 refuses to install
// beside the parser.
//
// `complexity: 4` and `max-lines-per-function: 50` hold `src/**`; `src/test/**` is exempt because a test narrates one
// scenario end to end. `linebreak-style: unix` because the suite runs on Windows too (.gitattributes: eol=lf).
import js from '@eslint/js';
import globals from 'globals';
import tseslint from 'typescript-eslint';

// Boundaries of the shipped sources. A later block REPLACES an earlier block's `no-restricted-syntax` /
// `no-restricted-imports` for the same file, so each file group gets ONE merged list, built here.

/** A string spelt in the source: a literal, or a part of a template. */
const spelt = (pattern, message) => [
  { selector: `Literal[value=${pattern}]`, message },
  { selector: `TemplateElement[value.raw=${pattern}]`, message },
];
const ROOT_WORDS = '-u|root|--user|--timer|--confirm|--manual|--preview|--detach|--only|--process|--entry|--stop|--request';
const rootWord = (words) => spelt(`/^(${words})$/`, 'A root or config argv word belongs to src/root/rootCall.ts (`config`: src/config/configCall.ts).');

/** What no shipped module may spell or do, and the ONE module (`home`) where it is allowed — wholly, or but for `instead`. */
const HOMES = [
  { home: 'src/root/rootCall.ts', ban: rootWord(`${ROOT_WORDS}|config`), instead: rootWord('--user|--timer|config') },
  { home: 'src/config/configCall.ts', ban: rootWord(`${ROOT_WORDS}|config`), instead: rootWord(ROOT_WORDS) },
  // It spells `config get`, which only reads.
  { home: 'src/client/verbs.ts', ban: [], instead: rootWord(`${ROOT_WORDS}|set|reset`) },
  // The terminal of an installation in WSL is root's; the daemon's own root words are not spelt there.
  { home: 'src/install/installCommand.ts', ban: spelt('/\\bsudo\\b/', '`sudo` is spelt in the install command alone.'), instead: rootWord(`${ROOT_WORDS.replace('-u|root|', '')}|config`) },
  { home: 'src/scheduler/registerScript.ts', ban: spelt('/Register-ScheduledTask -|DeleteTask\\(|CreateFolder\\(|DeleteFolder\\(/', 'Registering and deleting a task belongs to registerScript.ts.') },
  { home: 'src/scheduler/runScript.ts', ban: spelt('/\\.Run(Ex)?\\(/i', 'Starting a task belongs to runScript.ts.') },
  { home: 'src/client/WslCareClient.ts', ban: spelt('/^(-d|--cd|--exec|--list|--quiet|--running|-l|-v|\\/opt\\/wsl-care\\/bin\\/wsl-care)$/', 'wsl.exe argv is built by WslCareClient.ts alone.') },
  { home: 'src/install/installUi.ts', ban: [{ selector: 'CallExpression[callee.property.name="createTerminal"]', message: 'Only the install UI opens a terminal.' }] },
  { home: 'src/archive/judgedFolder.ts', ban: [{ selector: 'TSAsExpression[typeAnnotation.typeName.name="JudgedFolder"]', message: 'A JudgedFolder comes from judgedFolderOf, never from a cast.' }] },
  { home: 'src/wsl/distroTarget.ts', ban: [{ selector: 'TSAsExpression[typeAnnotation.typeName.name="DistroName"]', message: 'A DistroName comes from listedNameOf, never from a cast.' }] },
  {
    home: 'src/process/runner.ts',
    ban: ['ImportExpression[source.value=/child_process/]', 'CallExpression[callee.name="require"][arguments.0.value=/child_process/]']
      .map((selector) => ({ selector, message: 'Only the runner seam starts a process.' })),
  },
];
const NO_JSON_IN_TEMPLATE = {
  selector: 'TemplateLiteral > CallExpression[callee.object.name="JSON"][callee.property.name="stringify"]',
  message: 'JSON is not an escape for a script or a command line.',
};

/** The merged `no-restricted-syntax` of `file` — or of every module that is no home. */
function syntaxFor(file) {
  const own = HOMES.find((h) => h.home === file);
  const others = HOMES.filter((h) => h !== own && !(own?.instead !== undefined && h.instead !== undefined));
  const selectors = [...others.flatMap((h) => h.ban), ...(own?.instead ?? []), NO_JSON_IN_TEMPLATE];

  return ['error', ...new Map(selectors.map((s) => [s.selector, s])).values()];
}

/** The module boundaries, by name: what an import may not match. */
const IMPORTS = {
  childProcess: { regex: '^(node:)?child_process$', message: 'Only src/process/runner.ts starts a process.' },
  rootCall: { regex: '(^|/)rootCall(\\.js)?$', message: 'Only src/root/cleanupController.ts and src/settingsPage/settingsFlow.ts make a root call.' },
  configCall: { regex: 'config/configCall(\\.js)?$', message: 'Only src/archive/archiveFlow.ts and src/settingsPage/settingsFlow.ts write the user layer.' },
  elevated: { regex: '/elevated(Launcher|Engine)(\\.js)?$', message: 'Only the GPU and Windows Time flows elevate.' },
  elevatedFlows: { regex: '(^|/)(gpu|windowsTime)/|powershell/engineHost', message: 'The Windows tasks run as the person, never through an elevated flow.' },
  bundledExe: { regex: 'client/WindowsCareClient(\\.js)?$|(^|/)bundled/', message: 'The bundled exe never reaches an elevated or root module.' },
  page: { regex: '(^|/)webview/|vscode-webview-kit', message: 'The host never imports the page half or its kit.' },
  host: { regex: '^vscode$|^node:|^\\.\\./', message: 'A page module imports only its own folder and the kit.' },
  kitEntry: { regex: 'vscode-webview-kit(?!/components(\\.css)?$)', message: "Only the kit's /components and /components.css." },
};
const HOST = ['childProcess', 'rootCall', 'configCall', 'elevated', 'page'];
const hostBut = (allowed, ...more) => [...HOST.filter((name) => !allowed.includes(name)), ...more];

/** Which boundaries hold where; of two groups that match a file, the later one counts. */
const IMPORT_GROUPS = [
  { files: ['src/**/*.ts'], names: HOST },
  { files: ['src/webview/**/*.ts'], names: ['host', 'kitEntry', 'childProcess'] },
  { files: ['src/windowsTasks/**/*.ts', 'src/scheduler/**/*.ts'], names: hostBut([], 'elevatedFlows') },
  { files: ['src/gpu/**/*.ts', 'src/extension.ts'], names: hostBut(['elevated']) },
  { files: ['src/windowsTime/**/*.ts', 'src/powershell/**/*.ts'], names: hostBut(['elevated'], 'bundledExe') },
  { files: ['src/root/**/*.ts'], names: hostBut([], 'bundledExe') },
  { files: ['src/root/cleanupController.ts'], names: hostBut(['rootCall'], 'bundledExe') },
  { files: ['src/archive/archiveFlow.ts'], names: hostBut(['configCall']) },
  // Automatic updates are root's own setting: the one root call outside the cleanups.
  { files: ['src/settingsPage/settingsFlow.ts'], names: hostBut(['configCall', 'rootCall'], 'bundledExe') },
  { files: ['src/process/runner.ts'], names: hostBut(['childProcess']) },
];
const TESTS = 'src/test/**/*.ts';

const BOUNDARIES = [
  { files: ['src/**/*.ts'], ignores: [TESTS], rules: { 'no-restricted-syntax': syntaxFor(undefined) } },
  ...HOMES.map(({ home }) => ({ files: [home], rules: { 'no-restricted-syntax': syntaxFor(home) } })),
  ...IMPORT_GROUPS.map(({ files, names }) => ({
    files, ignores: [TESTS], rules: { 'no-restricted-imports': ['error', { patterns: names.map((name) => IMPORTS[name]) }] },
  })),
  {
    files: [TESTS],
    ignores: ['src/test/support/suites.ts'],
    rules: {
      'no-restricted-imports': ['error', { paths: ['node:test', 'test'].map((name) => ({
        name, importNames: ['default', 'test', 'it', 'describe', 'suite'], message: 'Declare a test with critical() or additional() of support/suites.ts.',
      })) }],
    },
  },
];

/** The page scripts build the DOM with createElement and textContent only; the host does everything else. */
const PAGE_SINKS = ['innerHTML', 'outerHTML', 'insertAdjacentHTML', 'write', 'writeln', 'eval', 'Function', 'srcdoc', 'setTimeout', 'setInterval', 'fetch'];
const NO_PAGE_SINK = ['Identifier[name=', 'Literal[value='].map((node) => ({
  selector: `${node}/^(${PAGE_SINKS.join('|')})$/]`, message: 'No HTML sink, no eval, no timer and no network in a page script.',
}));

export default tseslint.config(
  {
    ignores: ['out/**', 'dist/**', 'node_modules/**', '.vscode-test/**'],
  },
  {
    // A disable that has stopped being needed is an exemption nobody granted.
    linterOptions: { reportUnusedDisableDirectives: 'error' },
  },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    rules: {
      'linebreak-style': ['error', 'unix'],
    },
  },
  {
    files: ['src/**/*.ts'],
    languageOptions: {
      parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname },
    },
    rules: {
      '@typescript-eslint/no-floating-promises': 'error',
      '@typescript-eslint/no-unused-vars': ['error', {
        argsIgnorePattern: '^_',
        varsIgnorePattern: '^_',
        caughtErrorsIgnorePattern: '^_',
        ignoreRestSiblings: true,
      }],
      'max-lines': ['error', { max: 800, skipBlankLines: false, skipComments: false }],
      complexity: ['error', 4],
      'max-lines-per-function': ['error', 50],
    },
  },
  {
    files: ['src/test/**/*.ts'],
    rules: {
      'max-lines': 'off',
      complexity: 'off',
      'max-lines-per-function': 'off',
    },
  },
  {
    // The full view's page code (W0 of todo/PLAN_disk_health_E18.md) is compiled by its OWN program, with the DOM
    // (tsconfig.webview.json), and tsconfig.json excludes it — so the type-aware rules read that program, not the host's.
    files: ['src/webview/**/*.ts'],
    languageOptions: {
      parserOptions: { projectService: false, project: ['./tsconfig.webview.json'], tsconfigRootDir: import.meta.dirname },
    },
  },
  {
    // The panel's page script (E5.S2): plain browser JavaScript run inside the webview, outside the TypeScript
    // program — the same complexity and length limits as src/**, and only the webview's globals.
    files: ['media/**/*.js'],
    languageOptions: {
      sourceType: 'script',
      globals: { ...globals.browser, acquireVsCodeApi: 'readonly' },
    },
    rules: {
      complexity: ['error', 4],
      'max-lines-per-function': ['error', 50],
      'no-restricted-syntax': ['error', ...NO_PAGE_SINK],
    },
  },
  ...BOUNDARIES,
  {
    // The `.mjs` scripts and this file are node scripts outside the TypeScript program.
    files: ['**/*.mjs'],
    languageOptions: { globals: globals.node },
  },
);
