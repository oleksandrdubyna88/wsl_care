using System.Globalization;

using WslCare.Core.Processes.Policy;

namespace WslCare.Core.WslContainers;

/// <summary>
/// <c>wslc.exe</c>, the program of WSL containers, and the ONE shape in which the product runs a command inside one of its sessions:
/// <c>wslc.exe --session &lt;name&gt; system session run timeout --kill-after=5s &lt;seconds&gt; &lt;command&gt; …</c>.
/// </summary>
/// <remarks>The <c>timeout</c> runs inside the session: when our side of a call is killed, the command inside goes on (measured 2027-01-02),
/// so it needs an end of its own, before ours.</remarks>
public static class WslcArgv
{
    public const string Program = "wslc.exe";

    /// <summary>How long a command inside may still take after its time is over.</summary>
    public const int KillAfterSeconds = 5;

    private static readonly SlotKind.Number Seconds = new(1, 7_200);

    private static readonly string KillAfter = string.Create(CultureInfo.InvariantCulture, $"--kill-after={KillAfterSeconds}s");

    private static readonly IReadOnlyList<string> Words = ["system", "session", "run"];

    /// <summary>How many arguments stand before the command inside, without the program.</summary>
    private const int Before = 8;

    /// <summary>A template of <paramref name="command"/> inside a session. Its first two slots are the session and the time limit in seconds.</summary>
    public static IReadOnlyList<ArgPart> Inside(params IReadOnlyList<ArgPart> command) =>
    [
        new ArgPart.Literal("--session"), new ArgPart.Slot("session", new SlotKind.WslcSession()), .. Words.Select(w => new ArgPart.Literal(w)),
        new ArgPart.Literal("timeout"), new ArgPart.Literal(KillAfter), new ArgPart.Slot("seconds", Seconds), .. command,
    ];

    /// <summary><paramref name="command"/> inside some session, as the policy reads it: for a question to the never-list, never run.</summary>
    internal static IReadOnlyList<string> Around(IReadOnlyList<string> command) =>
        [Program, "--session", SlotKind.WslcSession.Prefix + "x", .. Words, "timeout", KillAfter, "1", .. command];

    /// <summary>The command that an argv in the one shape runs inside a session; <c>null</c> for every other argv.</summary>
    public static IReadOnlyList<string>? Payload(IReadOnlyList<string> argv) =>
        Checks.All(
            argv,
            a => a.Count > Before + 1,
            a => string.Equals(a[0], Program, StringComparison.Ordinal),
            a => a[1] == "--session" && new SlotKind.WslcSession().Accepts(a[2]),
            a => a.Skip(3).Take(3).SequenceEqual(Words, StringComparer.Ordinal),
            a => a[6] == "timeout" && a[7] == KillAfter && Seconds.Accepts(a[8]))
            ? [.. argv.Skip(Before + 1)]
            : null;
}
