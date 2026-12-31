#!/usr/bin/env node
/**
 * Checks the packaged .vsix — the ARTEFACT, not the source (plan §15g M8; the family's "Verify the ARTEFACT" rule):
 *
 *   1. `vsce ls --no-dependencies` lists EXACTLY vsix-files.txt (what .vscodeignore's allowlist lets in);
 *   2. the .vsix itself is unzipped and its entries are checked by src/test/support/vsixCheck.ts — exactly the allowlist,
 *      no drive / home / mnt / wsl-share path, no user name of THIS machine (derived now, never stored; a service account
 *      such as a GitHub-hosted runner's `runner` is no person and is left out) or word of
 *      vsix-denylist.txt, no e-mail address, no source map, and a build stamp equal to the package version;
 *   3. with --release, the placeholder publisher is refused;
 *   4. the minimum daemon agrees everywhere it is held (E5 code round #2/#5): MIN_DAEMON_FOR_RENDER of the compiled
 *      out/client/handshake.js, the dist/min-daemon.json the bundle step emitted, the checked-in min-daemon.json the
 *      release guard reads at the tag, and — with --min-daemon <x.y.z>, the guard's own output — the minimum the guard
 *      found published and verified; the same for MIN_DAEMON_FOR_ACTIONS (E6.S2, plan §15j M5) and --min-daemon-actions,
 *      for INSTALL_DAEMON (the release Install daemon types, #37) and --install-daemon, and for BUNDLED_DAEMON (the release
 *      whose Windows build the .vsix carries, E7.S5a) and --bundled-daemon;
 *   5. with --root-allowed false (the guard's root_allowed, plan §15j B3 / §15k #7), a bundle that carries the root module
 *      is refused: the first public extension stays root-free.
 *
 *     node scripts/check-vsix.mjs [<file.vsix>] [--release] [--min-daemon <x.y.z>] [--min-daemon-actions <x.y.z>]
 *                                  [--install-daemon <x.y.z>] [--bundled-daemon <x.y.z>] [--root-allowed true|false]
 *                                  (default: <name>-win32-x64-<version>.vsix, from package.json; reads out/ and dist/ — compile and bundle first)
 *     node scripts/check-vsix.mjs --print-default-name [<version>]   (the default name alone, E7.S5a)
 *
 * Exit 0 clean, 1 findings (each printed), 2 usage / missing inputs. The findings name the entry and the kind of leak;
 * a denied word itself is never printed.
 */
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { homedir, userInfo } from 'node:os';
import { basename, dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const require = createRequire(import.meta.url);
const SUPPORT = join(ROOT, 'out', 'test', 'support');

function fail(message, code) {
  console.error(`check-vsix: ${message}`);
  process.exit(code);
}

/**
 * The one platform the package targets (E7.S5a, research/PLAN_bundle_windows_binary.md §3.3): `npm run package` is
 * `vsce package --target win32-x64`, and vsce 4.0.0 names a targeted package `<name>-<target>-<version>.vsix`. The Node twin
 * of lib/extension-package.sh's `vsix_name` and ReleaseFiles.ExtensionVsix — ExtensionPackageNameTests holds the three equal.
 */
const TARGET = 'win32-x64';
const manifest = JSON.parse(readFileSync(join(ROOT, 'package.json'), 'utf8'));
const defaultName = (version) => `${manifest.name}-${TARGET}-${version}.vsix`;

// `--print-default-name [<version>]`: the name, and nothing else — answered before anything compiled is needed, so the
// daemon's CI legs (no npm) can ask it too.
if (process.argv[2] === '--print-default-name') {
  console.log(defaultName(process.argv[3] ?? manifest.version));
  process.exit(0);
}

if (!existsSync(join(SUPPORT, 'vsixCheck.js'))) {
  fail('out/test/support/vsixCheck.js is missing — run `npm run compile` (or npm test) first', 2);
}
const { listLines, machineUserNameSplit, minDaemonFindings, vsixFindings } = require(join(SUPPORT, 'vsixCheck.js'));
const { BUNDLED_DAEMON, INSTALL_DAEMON, INSTALL_DAEMON_SHA256, MIN_DAEMON_FOR_ACTIONS, MIN_DAEMON_FOR_RENDER } = require(join(ROOT, 'out', 'client', 'handshake.js'));
const { readZip } = require(join(SUPPORT, 'zipFile.js'));
const { digestOf } = require(join(SUPPORT, 'bundledExe.js'));

const args = process.argv.slice(2);
const release = args.includes('--release');
const VALUED = ['--min-daemon', '--min-daemon-actions', '--install-daemon', '--bundled-daemon', '--root-allowed'];

/** The value after a valued option, checked against its pattern — or undefined when the option is absent. */
function valueOf(option, pattern, what) {
  const at = args.indexOf(option);
  const value = at < 0 ? undefined : args[at + 1];
  if (at >= 0 && (value === undefined || !pattern.test(value))) {
    fail(`${option} takes ${what}`, 2);
  }
  return value;
}

const released = valueOf('--min-daemon', /^\d+\.\d+\.\d+$/, "the release guard's x.y.z");
const releasedActions = valueOf('--min-daemon-actions', /^\d+\.\d+\.\d+$/, "the release guard's x.y.z");
const releasedInstall = valueOf('--install-daemon', /^\d+\.\d+\.\d+$/, "the release guard's x.y.z");
const releasedBundled = valueOf('--bundled-daemon', /^\d+\.\d+\.\d+$/, "the release guard's x.y.z");
const rootAllowedText = valueOf('--root-allowed', /^(true|false)$/, 'true or false (the release guard\'s root_allowed)');
const rootAllowed = rootAllowedText === undefined ? undefined : rootAllowedText === 'true';
const positional = args.filter((a, i) => a !== '--release' && !VALUED.includes(a) && !VALUED.includes(args[i - 1]));
const { version } = manifest;
// The file `vsce package --target win32-x64` writes — its name and version read from the manifest, never retyped beside it.
const vsix = positional[0] ?? join(ROOT, defaultName(version));
if (positional.length > 1 || !existsSync(vsix)) {
  fail(`usage: check-vsix.mjs [<file.vsix>] [--release] — ${vsix} does not exist (npm run package writes it)`, 2);
}

const expected = listLines(readFileSync(join(ROOT, 'vsix-files.txt'), 'utf8'));
const denylist = listLines(readFileSync(join(ROOT, 'vsix-denylist.txt'), 'utf8'));

// vsce's own listing, from the installed devDependency (the lock file's exact version), started without a shell.
const vsce = join(ROOT, 'node_modules', '@vscode', 'vsce', 'vsce');
const listed = spawnSync(process.execPath, [vsce, 'ls', '--no-dependencies'], { cwd: ROOT, encoding: 'utf8', timeout: 120_000 });
if (listed.status !== 0) {
  fail(`vsce ls failed (${listed.status ?? listed.signal}): ${listed.stderr}`, 2);
}
const lsFindings = [];
const lsLines = listLines(listed.stdout);
if (JSON.stringify([...lsLines].sort()) !== JSON.stringify([...expected].sort())) {
  lsFindings.push(`vsce ls --no-dependencies lists [${lsLines.join(', ')}], vsix-files.txt says [${expected.join(', ')}]`);
}

/** A JSON file as parsed, or undefined when it is missing or not JSON — minDaemonFindings names either as unreadable. */
function jsonOrUndefined(file) {
  try {
    return JSON.parse(readFileSync(file, 'utf8'));
  } catch {
    return undefined;
  }
}

// A service account (a GitHub-hosted runner's `runner` / `runneradmin`, …) is no person and is left out — SERVICE_ACCOUNTS.
const { personal: names, serviceAccounts } = machineUserNameSplit([userInfo().username, process.env.USERNAME, process.env.USER, basename(homedir())]);
// E7.S5a: the digest the fetch wrote beside the bundled exe — the ONLY key to its text-scan exemption; a release requires it.
const digestFile = join(ROOT, 'bin', 'wsl-care.exe.sha256');
const bundledExeDigest = existsSync(digestFile) ? digestOf(readFileSync(digestFile, 'utf8')) : undefined;
const emitted = jsonOrUndefined(join(ROOT, 'dist', 'min-daemon.json'));
const checkedIn = jsonOrUndefined(join(ROOT, 'min-daemon.json'));
const minDaemon = [
  ...minDaemonFindings({ constant: MIN_DAEMON_FOR_RENDER, emitted, checkedIn, released }, 'minDaemonForRender'),
  ...minDaemonFindings({ constant: MIN_DAEMON_FOR_ACTIONS, emitted, checkedIn, released: releasedActions }, 'minDaemonForActions'),
  ...minDaemonFindings({ constant: INSTALL_DAEMON, emitted, checkedIn, released: releasedInstall }, 'installDaemon'),
  ...minDaemonFindings({ constant: INSTALL_DAEMON_SHA256, emitted, checkedIn, released: undefined }, 'installerSha256'),
  ...minDaemonFindings({ constant: BUNDLED_DAEMON, emitted, checkedIn, released: releasedBundled }, 'bundledDaemon'),
];
const findings = [
  ...lsFindings,
  ...minDaemon,
  ...vsixFindings(readZip(readFileSync(vsix)), { expectedFiles: expected, deniedWords: [...names, ...denylist], release, bundledExeDigest, ...(rootAllowed === undefined ? {} : { rootAllowed }) }),
];

if (findings.length > 0) {
  console.error(`check-vsix: ${basename(vsix)} — ${findings.length} finding(s):`);
  for (const finding of findings) {
    console.error(`  - ${finding}`);
  }
  process.exit(1);
}
console.log(`check-vsix: ${basename(vsix)} — ${expected.length} allowlisted files, no leak, build stamp ${version}${release ? ', publisher set' : ''}, minimum daemon ${MIN_DAEMON_FOR_RENDER} (actions ${MIN_DAEMON_FOR_ACTIONS}), installs ${INSTALL_DAEMON}, carries the Windows build of ${BUNDLED_DAEMON}${released === undefined ? '' : ' (the guard verified them)'}${rootAllowed === undefined ? '' : `, root module ${rootAllowed ? 'allowed' : 'refused'} by the tags`}; ${names.length} machine user name(s) and ${denylist.length} denylist word(s) checked${serviceAccounts.length === 0 ? '' : ` (left out as service account(s), no person: ${serviceAccounts.join(', ')})`}`);
