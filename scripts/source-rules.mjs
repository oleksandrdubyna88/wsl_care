#!/usr/bin/env node
/**
 * The rules a source file can break on its own, checked on every pull request in about a second: which file may delete,
 * move, start, signal or end something; what the policy may not read; how a workflow is written; what no public file may
 * hold; and that every C# test carries exactly one suite mark.
 *
 *   node scripts/source-rules.mjs
 *
 * A rule names its files, what it bans and one planted `bad` line. Before the files are read, every rule must find its own
 * `bad` line and must stay silent on its `ok` line, so a pattern that stopped matching fails the run instead of passing it.
 * A finding prints the file, the line and the rule, never the text: a leaked name must not be repeated in a public log.
 */
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { userInfo } from 'node:os';

const SRC = 'src_daemon/src/';
const CORE = `${SRC}WslCare.Core/`;
const FILES = `${CORE}Files/`;
const FILE_SEAM = ['PhysicalFileSystem.cs', 'PhysicalFileSystem.Archive.cs', 'PhysicalFileSystem.Archive.Windows.cs',
  'PhysicalFileSystem.Archive.Records.cs', 'BeneathWrites.cs', 'RegularFiles.cs'].map((f) => FILES + f);
const PROCESS_SEAM = `${CORE}Processes/ProcessCommandRunner.cs`;
const POLICY_FILES = ['Processes/Policy/NeverList.cs', 'Processes/Policy/CommandPolicy.cs', 'Processes/Policy/CommandCatalogue.cs',
  'Files/Deletion/DeletionPolicy.cs', 'Files/Deletion/ProtectedRoots.cs'].map((f) => CORE + f);
const RECURSIVE_DELETERS = [`${SRC}WslCare.Cli/Logging/LogRetention.cs`, `${CORE}Actions/UserCaches/CacheFolders.cs`,
  `${CORE}Records/RunRetention.cs`, `${CORE}Scheduler/Staging.Sweep.cs`, `${CORE}Updates/UpdateRun.cs`];
const SIGNAL_SEAM = `${CORE}Processes/ProcessSignals.cs`;
const JOB_SEAM = `${CORE}Processes/JobSupervisor.Win32.cs`;
const BUTTONS = 'src_vs_code/src/panel/commandButtons.ts';
/** A rule that names a file is void once that file is renamed, so each named file must exist. */
const NAMED = [...FILE_SEAM, ...POLICY_FILES, ...RECURSIVE_DELETERS, PROCESS_SEAM, SIGNAL_SEAM, JOB_SEAM, BUTTONS];
const NATIVE = 'rename|renameat2?|unlink|unlinkat|link|linkat|rmdir|MoveFileExW?|MoveFileW?|DeleteFileW?|RemoveDirectoryW?|CopyFileW?|CopyFile2|ReplaceFileW?';
const ENDS = '(?:(?:Nt|Zw)?Terminate(?:JobObject|Process|Thread)|AssignProcessToJobObject|CreateProcess\\w*)';

const product = (f) => f.startsWith(SRC) && f.endsWith('.cs');
const outside = (...allowed) => (f) => product(f) && !allowed.includes(f);
const workflow = (f) => /^\.github\/workflows\/[^/]+\.ya?ml$/.test(f);
/** Whole-line comments blanked, line numbers kept: prose that names a call is not a call. */
const code = (text) => text.replace(/^[ \t]*\/\/.*$/gm, '');
/** Every match of `pattern`, as offsets. */
const each = (pattern, read = (t) => t) => (text) => [...read(text).matchAll(pattern)].map((m) => m.index);

/** Names the tests and documents invent for a home or profile folder. Never a person's. */
const INVENTED = new Set(['user', 'me', 'ann', 'sam', 'alice', 'bob', 'zed', 'u', 'x', 'planted', 'name', 'public', 'default']);
const UNIT_TYPES = new Set(['service', 'socket', 'timer', 'scope', 'slice', 'mount', 'target', 'path', 'device', 'swap', 'automount', 'busname', 'snapshot', 'journal']);
const RESERVED_DOMAIN = /^(?:(?:[a-z0-9-]+\.)*example\.(?:com|org|net)|(?:[a-z0-9-]+\.)*(?:example|invalid|test))$/;

function homes(text) {
  return [...text.matchAll(/(?:\/home\/|\/mnt\/[A-Za-z]\/Users\/|(?<![A-Za-z0-9])[A-Za-z]:\\{1,2}Users\\{1,2})([A-Za-z0-9._-]+)/g)]
    .filter((m) => { const name = m[1].replace(/\.+$/, '').toLowerCase(); return name !== '' && !INVENTED.has(name); })
    .map((m) => m.index);
}

function addresses(text) {
  return [...text.matchAll(/[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.([A-Za-z]{2,}))(?![A-Za-z0-9-])/g)]
    .filter((m) => !UNIT_TYPES.has(m[2].toLowerCase()) && m[0].toLowerCase() !== 'noreply@anthropic.com' && !RESERVED_DOMAIN.test(m[1].toLowerCase()))
    .map((m) => m.index);
}

/** Every sentence in which the daemon writes the name of its target user: a copied answer must say `user`. */
const SENTENCE = /(?:\((?:e?s)\) of (?<a>[\w.-]+) kept|written\); target user: (?<b>[\w.-]+)|the user layer of (?<c>[\w.-]+)|run them as (?<d>[\w.-]+), not as root|is not in (?<e>[\w.-]+)'s bin folders|sessions as (?<f>[\w.-]+):|into the archive as (?<g>[\w.-]+):|their own commands as (?<h>[\w.-]+);|is (?:not )?installed for (?<i>[\w.-]+)(?=:|"|$)|a command run as (?<j>[\w.-]+) must start|the account \\?"(?<k>[\w.-]+)\\?" has no usable|, (?<l>[\w.-]+), \d+(?:\.\d+)? h old:)/gm;
function sentences(text) {
  return [...text.matchAll(SENTENCE)]
    .filter((m) => !INVENTED.has(Object.values(m.groups).find(Boolean).replace(/\.+$/, '').toLowerCase())).map((m) => m.index);
}

/** Every contributed command that names no button, or says "title" without an icon in the view's title bar. */
const BUTTON_OF = new Map([...(existsSync(BUTTONS) ? readFileSync(BUTTONS, 'utf8') : '').matchAll(/^\s+'(wslCare\.\w+)': \{ where: '(\w+)'/gm)].map((m) => [m[1], m[2]]));
function commandsWithoutButton(text) {
  const title = text.split('"view/title"')[1] ?? '';
  return [...text.matchAll(/"command":\s*"(wslCare\.\w+)"/g)]
    .filter((m) => !BUTTON_OF.has(m[1]) || (BUTTON_OF.get(m[1]) === 'title' && !title.includes(`"${m[1]}"`))).map((m) => m.index);
}

/** The account this machine runs under, unless it is a service: found as a whole word, and never printed. */
const SERVICE_ACCOUNTS = new Set(['runner', 'runneradmin', 'root', 'vscode', 'codespace', 'user']);
const ME = userInfo().username.toLowerCase();
const KNOWN_ME = ME.length >= 3 && !SERVICE_ACCOUNTS.has(ME) && !INVENTED.has(ME) ? ME : ['nobody', 'runs', 'this'].join('-'); // joined, so this file does not hold it
const myName = each(new RegExp(`(?<![A-Za-z0-9])${KNOWN_ME.replace(/[^a-z0-9]/g, '\\$&')}(?![A-Za-z0-9])`, 'gi'));

/** The jobs of a workflow in this repository's layout (two-space indent): name, offset and body. */
function jobs(text) {
  const start = text.search(/^jobs:\s*$/m);
  if (start < 0) return [];
  const heads = [...text.slice(start).matchAll(/^ {2}([\w-]+):\s*$/gm)].map((m) => start + m.index);
  return heads.map((at, i) => ({ at, body: text.slice(at, heads[i + 1] ?? text.length) }));
}
const jobsWithout = (pattern) => (text) => jobs(text).filter((j) => !pattern.test(j.body)).map((j) => j.at);

/** `${{` inside a `run:` value, on its line or in its block. */
function expressionsInRun(text) {
  const found = [];
  let offset = 0;
  let block = -1;
  for (const line of text.split('\n')) {
    const indent = line.search(/\S/);
    const run = /^(\s*(?:- )?)run:\s*(.*)$/.exec(line);
    if (block >= 0 && indent >= 0 && indent <= block) block = -1;
    if (run) block = run[1].length;
    if ((run || block >= 0) && line.includes('${{')) found.push(offset);
    offset += line.length + 1;
  }
  return found;
}

function checkoutsKeepingToken(text) {
  return [...text.matchAll(/^( *)- (?:name:.*\n\s+)?uses: actions\/checkout@.*\n((?:\1 .*\n|\s*\n)*)/gm)]
    .filter((m) => !/persist-credentials:\s*false/.test(m[2])).map((m) => m.index);
}

/** A test method that carries no suite mark, or both. The attributes of one method stand on consecutive lines. */
function unmarkedTests(text) {
  return [...text.matchAll(/(?:^[ \t]*\[[^\n]*\n)+/gm)]
    .filter((m) => /^\s*\[(?:Fact|Theory)\b/m.test(m[0]))
    .filter((m) => (m[0].match(/^\s*\[(?:Critical|Additional)\]/gm) ?? []).length !== 1)
    .map((m) => m.index);
}

/** A folder below the home that an action spells and does not declare in HomeRoots. */
function undeclaredHomeFolders(text) {
  const words = (args) => [...args.matchAll(/"([^"]*)"/g)].map((w) => w[1]).join('/');
  const declared = new Set([...text.matchAll(/HomeFolder\s*\.\s*Of\s*\(([^)]*)\)/g)].map((m) => words(m[1])));
  return [...text.matchAll(/CacheFolders\s*\.\s*UnderHome\s*\(\s*context\s*,((?:\s*"[^"]*"\s*,?)+)\)/g)]
    .filter((m) => !declared.has(words(m[1]))).map((m) => m.index);
}

const RULES = [
  { name: 'only the two seams delete, move or start a process', files: outside(PROCESS_SEAM, ...FILE_SEAM),
    find: each(/\b(?:File|Directory)\s*\.\s*(?:Delete|Move)\s*\(|\.\s*(?:Delete|MoveTo)\s*\(|\bProcess\s*\.\s*Start\s*\(|\bnew\s+Process\s*[({]/g),
    bad: 'var x = File\n  .Delete (path);', ok: 'files.DeleteFile(p, s); process.Kill(true);' },
  { name: 'only the file seam copies, replaces, renames or unlinks', files: outside(...FILE_SEAM),
    find: each(new RegExp(String.raw`\bFile\s*\.\s*(?:Copy|Replace)\s*\(|\bFileOptions\s*\.\s*DeleteOnClose\b|\bSetFileInformationByHandle\b|\bFileDisposition\w*|EntryPoint\s*=\s*"(?:${NATIVE})"|\b(?:extern|partial)\s+[\w.]+\s+(?:${NATIVE})\s*\(|\bnew\s+FileInfo\s*\([^;]*?\)\s*\.\s*(?:CopyTo|Replace)\s*\(`, 'g')),
    bad: '[LibraryImport("libc", EntryPoint = "renameat2")]', ok: 's.Replace("a", "b"); stream.CopyTo(other);' },
  { name: 'only the file seam copies or replaces through a FileInfo', files: outside(...FILE_SEAM),
    find: (text) => [...text.matchAll(/\b(?:FileInfo|var)\s+(\w+)\s*=\s*new\s+FileInfo\b/g)]
      .flatMap(([, name]) => each(new RegExp(String.raw`\b${name}\s*\.\s*(?:CopyTo|Replace)\s*\(`, 'g'))(text)),
    bad: 'var info = new FileInfo(a);\ninfo.CopyTo(b);', ok: 'var info = new FileInfo(a); other.Replace("a", "b");' },
  { name: 'only the signal seam signals a process', files: outside(SIGNAL_SEAM),
    find: each(/"(?:pidfd_send_signal|pidfd_open|kill|tgkill|tkill|sigqueue|killpg)"|\bProcess\s*\.\s*GetProcessById\s*\([^)]*\)\s*\.\s*Kill\b/g),
    bad: '[LibraryImport("libc", EntryPoint = "kill")]', ok: 'child.Kill(true);' },
  { name: 'only the job supervisor ends a process through a job or by its handle', files: outside(JOB_SEAM),
    find: each(new RegExp(String.raw`"${ENDS}"|\b${ENDS}\s*\(`, 'g')),
    bad: '_ = TerminateProcess (handle, 1);', ok: '// ends the job (TerminateJobObject) at the deadline' },
  { name: "the recursive delete has a closed list of callers, each below the state, log or cache folder or the update's own",
    files: outside(...RECURSIVE_DELETERS),
    find: each(/\.\s*DeleteDirectory(?!\w)/g, code), bad: 'Remove(files.DeleteDirectory);', ok: 'files.DeleteEmptyDirectory(path, scope);' },
  { name: 'the policy and the protected folders read no configuration',
    files: (f) => POLICY_FILES.includes(f),
    find: each(/\b(?:EffectiveConfig|ConfigKeys|ConfigLoadResult|ConfigLoader)\b/g), bad: 'EffectiveConfig config', ok: 'PolicyConfig x' },
  { name: '.wslconfig is read and never written',
    files: (f) => product(f) || (/^src_vs_code\/src\/.*\.ts$/.test(f) && !f.startsWith('src_vs_code/src/test/')),
    find: (text) => (/wslconfig/i.test(text) ? each(/\b(?:WriteFileAtomically|WritePrivateFileAtomically|CreateFileExclusively|ReplaceLinkWithFile|RewriteLines|MoveFile|MoveDirectory|DeleteFile|StreamWriter|FileStream)\b|\bAppendLine\s*\([^()]*,|\bFile\s*\.\s*(?:Write\w*|Create\w*|Append\w*|Open)\s*\(|\b(?:writeFile|writeFileSync|appendFile|appendFileSync|createWriteStream)\s*\(/g)(text) : []),
    bad: "await writeFile(join(home, '.wslconfig'), text);", ok: 'var wslconfig = 1; text.AppendLine("[wsl2]");' },
  { name: 'the seam that starts a process without the policy is for its own tests', files: outside(PROCESS_SEAM),
    find: each(/UnguardedForItsOwnTests/g), bad: 'Runner.UnguardedForItsOwnTests()', ok: 'Runner.Guarded()' },
  { name: 'a redaction that ran out of time redacts', files: (f) => f.startsWith(`${CORE}Processes/Redaction/`) && !f.endsWith('/SafeShapes.cs'),
    find: (text) => [...text.matchAll(/catch \(RegexMatchTimeoutException\)\s*\{([^}]*)\}/g)].filter((m) => !/return true|Unknown/.test(m[1])).map((m) => m.index),
    bad: 'catch (RegexMatchTimeoutException) { return false; }', ok: 'catch (RegexMatchTimeoutException) { return true; }' },
  { name: 'a Windows command line is split only inside the redaction', files: (f) => product(f) && !f.includes('/Redaction/') && !/\/Windows(?:CommandLine|Argv)\.cs$/.test(f),
    find: each(/\bWindows(?:CommandLine|Argv)\.Split\(/g), bad: 'WindowsArgv.Split(line)', ok: 'WindowsCommandLine.Shown(line)' },
  { name: 'the worktree scan starts no process', files: (f) => f.startsWith(`${CORE}Worktrees/`) && !/\/Git(?:Questions|Replies|Support)\.cs$/.test(f),
    find: each(/\bICommandRunner\b|\bCommandRequest\b|\bCommandTemplate\b|\bProcessStartInfo\b|\bProcess\s*\.\s*Start\b|ProcessCommandRunner/g), bad: 'ICommandRunner runner', ok: 'GitQuestions git' },
  { name: 'the CLI writes to a stream only through Output or the console sink', files: (f) => f.startsWith(`${SRC}WslCare.Cli/`) && f.endsWith('.cs') && !/\/(?:Output|AnsiConsoleSink)\.cs$/.test(f),
    find: each(/\.\s*Write(?:Line)?\s*\(/g), bad: 'stderr\n  .WriteLine(message);', ok: 'text.AppendLine(x); value.WriteTo(writer);' },
  { name: 'an action declares every home folder it spells', files: (f) => f.startsWith(`${CORE}Actions/`) && f.endsWith('.cs'),
    find: undeclaredHomeFolders, bad: 'CacheFolders.UnderHome(context, ".planted", "folder")', ok: 'HomeFolder.Of(".npm") CacheFolders.UnderHome(context, ".npm")' },
  { name: 'a unit sets no sandbox that would break a cleanup', files: (f) => f.startsWith('src_daemon/systemd/'),
    find: each(/^(?:ProtectHome|ProtectSystem|ProtectKernelTunables|ProtectClock|PrivateDevices|ProtectProc|PrivateUsers|PrivateTmp|CapabilityBoundingSet|DynamicUser|User)\s*=/gm), bad: 'ProtectHome=yes', ok: '# ProtectHome=yes\nNoNewPrivileges=yes' },
  { name: 'every command of the extension has a button (src/panel/commandButtons.ts)', files: (f) => f === 'src_vs_code/package.json',
    find: commandsWithoutButton, bad: '{ "command": "wslCare.planted" }', ok: '{ "command": "wslCare.openPanel" }' },
  { name: 'a workflow declares its permissions', files: workflow,
    find: (text) => (/^permissions:/m.test(text) ? [] : jobsWithout(/^ {4}permissions:/m)(text)), bad: 'jobs:\n  a:\n    runs-on: x\n', ok: 'permissions: {}\njobs:\n  a:\n    runs-on: x\n' },
  { name: 'a job has a time limit', files: workflow, find: jobsWithout(/^ {4}(?:timeout-minutes|uses):/m), bad: 'jobs:\n  a:\n    runs-on: x\n', ok: 'jobs:\n  a:\n    timeout-minutes: 5\n' },
  { name: 'an action is pinned to a commit, with its version beside it', files: workflow,
    find: each(/^\s*(?:- )?uses:\s*(?!\.\/)(?!\S+@[0-9a-f]{40}\s+#\s*v?\d)\S.*$/gm), bad: '      - uses: actions/checkout@v7', ok: `      - uses: actions/checkout@${'a'.repeat(40)} # v7.0.1` },
  { name: 'a checkout leaves no token behind', files: workflow, find: checkoutsKeepingToken,
    bad: '      - uses: actions/checkout@x\n      - run: y\n', ok: '      - uses: actions/checkout@x\n        with:\n          persist-credentials: false\n' },
  { name: 'no expression inside run:', files: workflow, find: expressionsInRun, bad: '      - run: |\n          echo ${{ github.ref }}', ok: '      - run: echo "$REF"\n        env:\n          REF: ${{ github.ref }}' },
  { name: 'no home or profile folder of a real account', files: () => true, find: homes, bad: ['', 'home', 'somebody', 'x'].join('/'), ok: '/home/user/x /home/<name>/y' },
  { name: 'no e-mail address', files: () => true, find: addresses, bad: ['somebody', 'mail.dev'].join('@'), ok: 'getty@tty1.service a@example.com' },
  { name: 'no sentence of the daemon with the name of a real target user', files: () => true, find: sentences,
    bad: ['the user layer', 'of somebody'].join(' '), ok: 'the user layer of user; the user layer of <name>' },
  { name: 'no name of the account that runs this check', files: () => true, find: myName, bad: `by ${KNOWN_ME}.`, ok: `x${KNOWN_ME}x` },
  { name: 'a C# test carries exactly one of [Critical] and [Additional]', files: (f) => f.startsWith('src_daemon/tests/') && f.endsWith('.cs'),
    find: unmarkedTests, bad: '    [Fact]\n    public void A() { }\n', ok: '    [Theory]\n    [Critical]\n    [InlineData(1)]\n    public void A(int x) { }\n' },
];

const broken = RULES.filter((r) => r.find(r.bad).length === 0 || r.find(r.ok).length > 0);
for (const rule of broken) console.error(`the rule itself is broken: ${rule.name}`);

const gone = NAMED.filter((file) => !existsSync(file));
for (const file of gone) console.error(`a rule names a file that does not exist: ${file}`);

const read = (file) => {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(readFileSync(file)); } catch { return null; }
};
const tracked = execFileSync('git', ['ls-files', '-z', '--cached', '--others', '--exclude-standard'], { encoding: 'utf8', maxBuffer: 1 << 26 }).split('\0').filter(Boolean);
const seen = new Map(RULES.map((r) => [r, 0]));
let findings = 0;
for (const file of tracked) {
  const rules = RULES.filter((r) => r.files(file));
  const text = rules.length > 0 ? read(file) : null;
  if (text === null) continue;
  for (const rule of rules) {
    seen.set(rule, seen.get(rule) + 1);
    for (const at of rule.find(text)) {
      findings++;
      console.error(`${file}:${text.slice(0, at).split('\n').length}: ${rule.name}`);
    }
  }
}
const idle = [...seen].filter(([, n]) => n === 0);
for (const [rule] of idle) console.error(`the rule reads no file, so it holds nothing: ${rule.name}`);
if (broken.length + gone.length + findings + idle.length > 0) process.exit(1);
console.log(`source-rules: ${RULES.length} rules over ${tracked.length} files, nothing found`);
