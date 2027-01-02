using WslCare.Core.Collectors;
using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>What <see cref="WslcHostCommands.Host"/> saw before <c>wslc.exe</c> is started.</summary>
/// <param name="Installed">Whether <c>wslc.exe</c> is where WSL installs it.</param>
/// <param name="Elevated">Whether this caller is elevated: wslc then works in another session.</param>
/// <param name="Account">The name of the account, as its own session is named after it.</param>
/// <param name="Machines">The processes of the virtual machines of WSL containers that run now.</param>
public sealed record WslcCaller(bool Installed, bool Elevated, string Account, IReadOnlyList<string> Machines)
{
    /// <summary>The account's own default session, by wslc's rule (source read 2027-01-02).</summary>
    public string Session => SlotKind.WslcSession.Prefix + Account;

    /// <summary>Whether the machine of <see cref="Session"/> runs. wslc changes some characters in the name of that process, and the rule is not
    /// known: with such a name the answer is no, which only makes the daemon act less.</summary>
    public bool MachineRuns => Account.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && Machines.Contains("vmmem" + Session, StringComparer.OrdinalIgnoreCase);

    public static Reading<WslcCaller> Parse(string stdout)
    {
        var lines = stdout.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0 || lines[^1] != WslcHostCommands.EndLine)
        {
            return Reading.Missing<WslcCaller>("the look at the caller of WSL containers printed no end");
        }

        if (One(lines, WslcHostCommands.ErrorTag) is { } error)
        {
            return Reading.Missing<WslcCaller>($"the look at the caller of WSL containers failed on Windows ({error})");
        }

        return bool.TryParse(One(lines, WslcHostCommands.ProgramTag), out var installed) && bool.TryParse(One(lines, WslcHostCommands.ElevatedTag), out var elevated)
            && One(lines, WslcHostCommands.AccountTag) is { Length: > 0 } account
            ? Reading.Of(new WslcCaller(installed, elevated, account, All(lines, WslcHostCommands.MachineTag)))
            : Reading.Missing<WslcCaller>("the look at the caller of WSL containers printed something else");
    }

    private static string? One(IEnumerable<string> lines, string tag) => All(lines, tag) is [var only] ? only : null;

    private static IReadOnlyList<string> All(IEnumerable<string> lines, string tag) =>
        [.. lines.Where(l => l.StartsWith(tag, StringComparison.Ordinal)).Select(l => l[tag.Length..])];
}
