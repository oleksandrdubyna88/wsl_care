import { createHash } from 'node:crypto';

import * as ts from 'typescript';

import { stringLiteralsOf } from './sourceScan';
import { at, parseXml } from './xmlTree';

/**
 * What the packaged `.vsix` may hold, checked on the ARTEFACT (plan §15g M8; the family's *Verify the ARTEFACT* rule):
 * `scripts/check-vsix.mjs` unzips the file vsce built and hands its entries here. Each check names the entry and why;
 * an empty list is a pass. The checks:
 *
 * 1. **The entry list is exactly the allowlist** — `vsix-files.txt` (what `vsce ls --no-dependencies` printed, checked
 *    in) under `extension/`, with vsce's three renames, plus the two files vsce writes itself. Nothing missing, nothing
 *    extra.
 * 2. **No machine path** — a drive path (`X:\` or `X:/`), `/home/`, `/mnt/`, a `\\wsl` share.
 * 3. **No user name** — the build machine's user name (derived when the check runs, never written into the repository)
 *    and every entry of `vsix-denylist.txt`, as whole words, in every entry. A machine name that is one of the
 *    {@link SERVICE_ACCOUNTS} is no person and is left out (a GitHub-hosted runner runs as `runner`, an ordinary word of
 *    the CHANGELOG — PR #47, run 37751902435). In `extension.js` only its STRING LITERALS are read (an identifier is
 *    code, not a leak — the bundle legitimately names a `runner`).
 * 4. **No e-mail address.**
 * 5. **No source map** — no `.map` entry, no `sourceMappingURL=`, no `sourcesContent`.
 * 6. **The build stamp is the package version** — `extension.js` carries exactly one `wsl-care-build <version>` literal
 *    (`src/buildStamp.ts`, stamped by `scripts/bundle.mjs`) and it equals `extension/package.json`'s version.
 * 7. **A release carries a real publisher** — with `release`, the placeholder publisher is refused (the owner creates the
 *    publisher at the E5 live gate; a `.vsix` cut before that must never reach the Marketplace).
 */

export const PUBLISHER_PLACEHOLDER = 'publisher-tbd';

/** The two files vsce writes into every `.vsix` beside the extension's own. */
export const VSIX_OWN_FILES: readonly string[] = ['[Content_Types].xml', 'extension.vsixmanifest'];

/** vsce renames these when it packs them (observed on @vscode/vsce 4.0.0). */
const RENAMES: Readonly<Record<string, string>> = { 'README.md': 'readme.md', 'CHANGELOG.md': 'changelog.md', LICENSE: 'LICENSE.txt' };

const BUNDLE_ENTRY = 'extension/dist/extension.js';
const MANIFEST_ENTRY = 'extension/package.json';
const STAMP_PREFIX = 'wsl-care-build ';

/** Binary entries are not read as text (the icon is checked by its own test: it carries no text chunk). */
const BINARY = /\.(png|jpe?g|gif|ico)$/i;

export interface VsixCheckOptions {
  /** The checked-in allowlist — `vsix-files.txt`, one path per line as `vsce ls` prints it. */
  readonly expectedFiles: readonly string[];
  /** Words that must not appear: the build machine's user name and `vsix-denylist.txt`. */
  readonly deniedWords: readonly string[];
  /** A release build: the placeholder publisher is refused. */
  readonly release: boolean;
  /**
   * The release guard's `root_allowed` (plan §15j B3, §15k #7): `false` refuses a bundle that carries the root module —
   * the first public extension stays root-free; absent (a pull request) asks nothing.
   */
  readonly rootAllowed?: boolean;
  /**
   * E7.S5a: the SHA-256 the fetch wrote beside the bundled exe (`bin/wsl-care.exe.sha256`, lower-case hex). The member at
   * EXACTLY `extension/bin/wsl-care.exe` is exempt from the text scan only when its bytes hash to this; absent, the exe is
   * refused and scanned — and a release requires it.
   */
  readonly bundledExeDigest?: string | undefined;
}

export type VsixEntries = ReadonlyMap<string, Buffer>;

/** The one member the text scan may skip — by this exact name, and only with its digest (research/PLAN_bundle_windows_binary.md §3.4). */
export const BUNDLED_EXE_ENTRY = 'extension/bin/wsl-care.exe';

export function sha256Hex(data: Buffer): string {
  return createHash('sha256').update(data).digest('hex');
}

/** Whether `name` is the bundled exe AND its bytes are the fetched member's. `.exe` is never exempt by extension. */
function exemptFromText(name: string, data: Buffer, digest: string | undefined): boolean {
  return name === BUNDLED_EXE_ENTRY && digest !== undefined && sha256Hex(data) === digest;
}

/** The bundled exe compared with its digest; a release needs the digest even before the exe is there. */
function exeFindings(entries: VsixEntries, release: boolean, digest: string | undefined): string[] {
  const exe = entries.get(BUNDLED_EXE_ENTRY);
  const needs = release && digest === undefined ? ['a release .vsix needs bin/wsl-care.exe.sha256 — the fetch\'s digest of the attested member (npm run fetch:windows-daemon)'] : [];
  if (exe === undefined) {
    return needs;
  }
  if (digest === undefined) {
    return [...needs, `the .vsix carries ${BUNDLED_EXE_ENTRY} but no digest was given to check it against (bin/wsl-care.exe.sha256)`];
  }
  const actual = sha256Hex(exe);

  return actual === digest ? [] : [`${BUNDLED_EXE_ENTRY} is not the fetched member: its SHA-256 is ${actual}, bin/wsl-care.exe.sha256 says ${digest}`];
}

/** Where vsce puts a file `vsce ls` names. */
export function vsixEntryName(file: string): string {
  return `extension/${RENAMES[file] ?? file}`;
}

function entryFindings(entries: VsixEntries, expected: readonly string[]): string[] {
  const want = new Set([...VSIX_OWN_FILES, ...expected.map(vsixEntryName)]);
  const have = [...entries.keys()];

  return [
    ...[...want].filter((name) => !entries.has(name)).map((name) => `the .vsix lacks ${name}, which the allowlist names`),
    ...have.filter((name) => !want.has(name)).map((name) => `the .vsix holds ${name}, which the allowlist does not name`),
  ];
}

/**
 * An e-mail address. A systemd unit name (`getty@tty1.service`, `serial-getty@ttyS0.service`) has the same shape — a template
 * unit is `<name>@<instance>.<type>` — and a changelog line quotes one, so a match whose LAST label is a systemd unit type is no
 * address. Only the last label counts: `user@service.example.com` still ends in `com`, and is still found.
 */
// Sibling lists of the same systemd unit types: `UnitTypes` in src_daemon/tests/WslCare.Scenarios/FixturePrivacy.cs and in
// src_daemon/tests/WslCare.TestSupport/FixtureIdentity.cs (C#; they add `journal` and fold case) — change them together.
export const UNIT_TYPES = ['service', 'socket', 'timer', 'mount', 'target', 'path', 'slice', 'scope', 'device', 'swap', 'automount', 'busname', 'snapshot'] as const;
const UNIT_TYPE_ALTERNATIVES = UNIT_TYPES.join('|');
const EMAIL_ADDRESS = new RegExp(String.raw`[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.(?!(?:${UNIT_TYPE_ALTERNATIVES})(?![A-Za-z0-9_-]))[A-Za-z]{2,}`);

const PATH_LEAKS: readonly { readonly what: string; readonly pattern: RegExp }[] = [
  // A letter of any language may stand before: in JSON, "extensión:\n" is a line end after a word.
  { what: 'a drive path', pattern: /(?<![\p{L}0-9])[A-Za-z]:[\\/]/u },
  { what: 'a /home/ path', pattern: /\/home\// },
  { what: 'a /mnt/ path', pattern: /\/mnt\// },
  { what: 'a \\\\wsl share', pattern: /\\\\wsl/i },
  { what: 'an e-mail address', pattern: EMAIL_ADDRESS },
  { what: 'a source map reference', pattern: /sourceMappingURL=|sourcesContent/ },
];

function lineOf(text: string, index: number): number {
  return text.slice(0, index).split('\n').length;
}

/**
 * The text a path is looked for in. The bundle is JavaScript, where one backslash is written as two: its escapes are
 * collapsed first, so `"System32\\wsl.exe"` (one backslash) is not a `\\wsl` share and `"\\\\wsl$"` (two) is.
 */
function pathText(name: string, text: string): string {
  return name === BUNDLE_ENTRY ? text.replace(/\\\\/g, '\\') : text;
}

function pathFindings(name: string, raw: string): string[] {
  const text = pathText(name, raw);

  return PATH_LEAKS.flatMap(({ what, pattern }) => {
    const found = pattern.exec(text);
    return found === null ? [] : [`${name}:${lineOf(text, found.index)} holds ${what}`];
  });
}

function escapeRegex(word: string): string {
  return word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** The text a denied word is looked for in: the bundle's string literals, or the whole file without `%APPDATA%`, which is the same on every PC. */
function wordText(name: string, text: string): string {
  return name === BUNDLE_ENTRY ? stringLiteralsOf(text, ts.ScriptKind.JS).join('\n') : text.replaceAll('%APPDATA%', '');
}

function wordFindings(name: string, text: string, words: readonly string[]): string[] {
  const haystack = wordText(name, text);

  return words.flatMap((word, index) => {
    const pattern = new RegExp(`(?<![A-Za-z0-9])${escapeRegex(word)}(?![A-Za-z0-9])`, 'i');
    return pattern.test(haystack) ? [`${name} holds denied word #${index + 1} (a user name or a denylist entry; not printed)`] : [];
  });
}

function textFindings(entries: VsixEntries, words: readonly string[], exeDigest: string | undefined): string[] {
  return [...entries].filter(([name, data]) => !BINARY.test(name) && !exemptFromText(name, data, exeDigest)).flatMap(([name, data]) => {
    const text = data.toString('utf8');
    return [...pathFindings(name, text), ...wordFindings(name, text, words)];
  });
}

function mapFindings(entries: VsixEntries): string[] {
  return [...entries.keys()].filter((name) => name.endsWith('.map')).map((name) => `the .vsix holds a source map, ${name}`);
}

function manifestOf(entries: VsixEntries): { version?: unknown; publisher?: unknown } {
  const raw = entries.get(MANIFEST_ENTRY);
  try {
    return raw === undefined ? {} : (JSON.parse(raw.toString('utf8')) as { version?: unknown; publisher?: unknown });
  } catch {
    return {};
  }
}

function stampFindings(entries: VsixEntries): string[] {
  const bundle = entries.get(BUNDLE_ENTRY);
  const version = manifestOf(entries).version;
  if (bundle === undefined || typeof version !== 'string') {
    return [`the build stamp cannot be compared: ${BUNDLE_ENTRY} or the version of ${MANIFEST_ENTRY} is missing`];
  }
  const stamps = stringLiteralsOf(bundle.toString('utf8'), ts.ScriptKind.JS).filter((s) => s.startsWith(STAMP_PREFIX));
  if (stamps.length !== 1) {
    return [`${BUNDLE_ENTRY} carries ${stamps.length} build stamps, not exactly one — was it bundled by scripts/bundle.mjs?`];
  }
  const stamped = stamps[0]?.slice(STAMP_PREFIX.length);

  return stamped === version ? [] : [`${BUNDLE_ENTRY} was built for ${stamped}, but the .vsix is version ${version} — the bundle is stale`];
}

/** The root module's region header, as esbuild writes it (unminified) — what makes a bundle root-capable. */
const ROOT_MARKER_LINE = '// src/root/rootCall.ts';

/** B3 (§15k #7): a release the tags do not allow a root path is refused when its bundle carries the root module. */
function rootFindings(entries: VsixEntries, rootAllowed: boolean | undefined): string[] {
  const bundle = entries.get(BUNDLE_ENTRY)?.toString('utf8') ?? '';

  return rootAllowed === false && bundle.split('\n').some((line) => line.trimEnd() === ROOT_MARKER_LINE)
    ? [`${BUNDLE_ENTRY} carries the root module (src/root/rootCall.ts), but this release may not: the first public extension stays root-free — an extension release is root-capable only after extension-v0.1.0 is tagged and above it (plan §15j B3, §15k #7)`]
    : [];
}

/** The one platform a release package targets (E7.S5a §3.3) — as the vsixmanifest's Identity says it, not the file name. */
const RELEASE_TARGET = 'win32-x64';

/**
 * The `TargetPlatform` attribute of the manifest's ONE `<Metadata><Identity>` — the parsed form, never a substring (own Fable
 * review of the code, finding 6: the same text in a comment, a description or another element is not the target). '' when
 * the manifest is outside the strict XML subset (a comment included) or has no single Identity: a release then fails loudly.
 */
function identityTarget(manifest: string): string {
  try {
    return at(parseXml(manifest), 'Metadata', 'Identity').attributes['TargetPlatform'] ?? '';
  } catch {
    return '';
  }
}

/** A release .vsix is `vsce package --target win32-x64`: its extension.vsixmanifest's Identity carries the target. */
function targetFindings(entries: VsixEntries, release: boolean): string[] {
  const manifest = entries.get('extension.vsixmanifest')?.toString('utf8') ?? '';

  return release && identityTarget(manifest) !== RELEASE_TARGET ? [`a release .vsix must target win32-x64: extension.vsixmanifest carries no TargetPlatform="${RELEASE_TARGET}" on its <Identity> (npm run package is vsce package --target win32-x64)`] : [];
}

function publisherFindings(entries: VsixEntries, release: boolean): string[] {
  const publisher = manifestOf(entries).publisher;

  return release && (publisher === PUBLISHER_PLACEHOLDER || typeof publisher !== 'string')
    ? [`a release .vsix carries the placeholder publisher "${String(publisher)}" — the owner creates the publisher first (E5 live gate, step 1)`]
    : [];
}

export function vsixFindings(entries: VsixEntries, options: VsixCheckOptions): string[] {
  return [
    ...entryFindings(entries, options.expectedFiles),
    ...mapFindings(entries),
    ...textFindings(entries, options.deniedWords, options.bundledExeDigest),
    ...exeFindings(entries, options.release, options.bundledExeDigest),
    ...stampFindings(entries),
    ...publisherFindings(entries, options.release),
    ...targetFindings(entries, options.release),
    ...rootFindings(entries, options.rootAllowed),
  ];
}

/** The lines of a list file (`vsix-files.txt`, `vsix-denylist.txt`): trimmed, without blanks and `#` comments. */
export function listLines(text: string): string[] {
  return text.split(/\r?\n/).map((line) => line.trim()).filter((line) => line.length > 0 && !line.startsWith('#'));
}

/**
 * Accounts a machine runs the check under that are a SERVICE, never a person — so a machine name equal to one of them is
 * not looked for. The same list, with the same reasons, as `FixturePrivacy.ServiceAccounts`
 * (`src_daemon/tests/WslCare.Scenarios/FixturePrivacy.cs`), and `FixturePrivacyTests` holds the two EQUAL. Why it exists:
 * a GitHub-hosted runner's account is `runner`, an ordinary word of this repository's prose, and release-please's
 * 0.2.0 CHANGELOG section ("the runner seam takes stdin") turned both CI legs red (PR #47, run 37751902435). The
 * narrowed guarantee, stated: a person whose login is literally one of these is not looked for by name — their name
 * identifies nobody; the path rules still refuse `/home/…` and `X:\…` whatever the name.
 */
export const SERVICE_ACCOUNTS: readonly string[] = [
  'runner', // GitHub-hosted runners, the Linux and macOS images
  'runneradmin', // GitHub-hosted runners, the Windows image
  'root', // a container, or the distro's superuser
  'vscode', // the default account of a VS Code dev container
  'codespace', // GitHub Codespaces
  'user', // the anonymised data's own placeholder account
];

/** The build machine's names, split into the ones that could be a person's and the service accounts left out. */
export interface MachineUserNameSplit {
  readonly personal: readonly string[];
  readonly serviceAccounts: readonly string[];
}

/**
 * The build machine's user name, as many ways as it can be read — `os.userInfo()`, `USERNAME`, `USER`, the home
 * folder's last segment — deduplicated, case-folded, each at least three characters (a shorter one matches too much to
 * mean anything), and split: a {@link SERVICE_ACCOUNTS} name is no person. Derived when the check runs, so no name is
 * ever written into the repository.
 */
export function machineUserNameSplit(candidates: readonly (string | undefined)[]): MachineUserNameSplit {
  const names = [...new Set(candidates.map((c) => (c ?? '').trim()).filter((c) => c.length >= 3).map((n) => n.toLowerCase()))];
  const service = new Set(SERVICE_ACCOUNTS);

  return { personal: names.filter((n) => !service.has(n)), serviceAccounts: names.filter((n) => service.has(n)) };
}

/** The names the leak check denies for this machine: the personal half of {@link machineUserNameSplit}. */
export function machineUserNames(candidates: readonly (string | undefined)[]): string[] {
  return [...machineUserNameSplit(candidates).personal];
}

/** The minimum daemon as each place that holds it says it (E5 code round #2/#5). */
export interface MinDaemonInputs {
  /** `MIN_DAEMON_FOR_RENDER` of the compiled `out/client/handshake.js` — the source of truth. */
  readonly constant: string;
  /** `dist/min-daemon.json` as parsed — what the bundle step that built this .vsix emitted. */
  readonly emitted: unknown;
  /** `src_vs_code/min-daemon.json` as parsed — the artefact the release guard reads at the tag. */
  readonly checkedIn: unknown;
  /** The release guard's `min_daemon` output (`--min-daemon`): the minimum it found published and verified. */
  readonly released?: string | undefined;
}

/**
 * The pins `min-daemon.json` holds: the daemon this build renders, the one it acts with (E6.S2, §15j M5), the release
 * an installation takes, with the hash of its installer, and the release whose Windows build the `.vsix` carries (E7.S5a).
 */
export type MinDaemonKey = 'minDaemonForRender' | 'minDaemonForActions' | 'installDaemon' | 'installerSha256' | 'bundledDaemon';

function minDaemonOf(json: unknown, key: MinDaemonKey): string | undefined {
  const value = typeof json === 'object' && json !== null && !Array.isArray(json) ? (json as Record<string, unknown>)[key] : undefined;

  return typeof value === 'string' ? value : undefined;
}

/**
 * They must agree: the compiled constant, what the bundle step emitted, the checked-in artefact the guard read and —
 * at a release — the minimum the guard verified. One finding per place that disagrees, naming it and what to do.
 */
export function minDaemonFindings(inputs: MinDaemonInputs, key: MinDaemonKey = 'minDaemonForRender'): string[] {
  const { constant, emitted, checkedIn, released } = inputs;
  const shown = (value: string | undefined): string => (value === undefined ? 'nothing readable' : value);
  const which = key === 'minDaemonForRender' ? '' : ` for ${key}`;
  const guard = {
    minDaemonForRender: `the minimum daemon ${released ?? ''}, but this .vsix renders ${constant}`,
    minDaemonForActions: `the actions minimum ${released ?? ''}, but this .vsix acts with ${constant}`,
    installDaemon: `the daemon to install ${released ?? ''}, but this .vsix installs ${constant}`,
    installerSha256: `the installer ${released ?? ''}, but this .vsix runs ${constant}`,
    bundledDaemon: `the bundled daemon ${released ?? ''}, but this .vsix carries the Windows build of ${constant}`,
  }[key];

  return [
    ...(minDaemonOf(emitted, key) === constant ? [] : [`dist/min-daemon.json says ${shown(minDaemonOf(emitted, key))}${which}, handshake.ts says ${constant} — the bundle step that built this .vsix saw another constant (run npm run bundle)`]),
    ...(minDaemonOf(checkedIn, key) === constant ? [] : [`src_vs_code/min-daemon.json (what the release guard reads at the tag) says ${shown(minDaemonOf(checkedIn, key))}${which}, handshake.ts says ${constant} — change both in one commit`]),
    ...(released === undefined || released === constant ? [] : [`the release guard verified ${guard}`]),
  ];
}
