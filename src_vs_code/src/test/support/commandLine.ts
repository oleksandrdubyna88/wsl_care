/**
 * What `powershell.exe` makes of an argument text with NO double quote: `CommandLineToArgvW` splits it on whitespace (a
 * backslash is literal unless a quote follows it) and PowerShell joins everything after `-Command` with single spaces. A
 * script survives the trip byte for byte only if it has no double quote, no tab, no newline and no run of two spaces —
 * `guardScript` is held to that (and to no `%`, which Task Scheduler would expand) by its tests.
 */
export function commandAfterArgv(argumentText: string): string {
  const words = argumentText.split(/[ \t]+/).filter((w) => w !== '');
  const at = words.indexOf('-Command');

  return at < 0 ? '' : words.slice(at + 1).join(' ');
}
