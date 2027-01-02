using WslCare.Core.Config;
using System.Text.RegularExpressions;

namespace WslCare.Core.Config;

/// <summary>
/// What a text key accepts (plan §15q R1.3, review B1) — a closed set of shapes, so a text value can never be free text. A new
/// kind of text is a new record here, reviewed; there is no "anything" rule.
/// </summary>
public abstract record TextRule
{
    private TextRule()
    {
    }

    /// <summary>The rule in the words of a refusal message.</summary>
    public abstract string Describe { get; }

    /// <summary>Why <paramref name="value"/> is refused; empty when it is accepted.</summary>
    public abstract string Problem(string value);

    /// <summary>Why a well-formed value is refused only by what THIS build's catalogues hold — a refusal a later release may widen,
    /// so a layer written for an older build may carry it; empty otherwise. The loader leaves such a list member out with a
    /// notice instead of failing the layer (plan E14 S2c, own code review finding 3); <c>config set</c> still refuses it.</summary>
    public virtual string Outdated(string value) => string.Empty;

    /// <summary>Exactly one of <paramref name="Values"/>, compared ordinally. The order is the order "lower" means
    /// (<c>logging.minimumLevel</c>: Verbose before Debug before Information).</summary>
    public sealed record OneOf(IReadOnlyList<string> Values) : TextRule
    {
        public override string Describe => $"one of: {string.Join(", ", Values)}";

        public override string Problem(string value) => Values.Contains(value, StringComparer.Ordinal) ? string.Empty : $"not {Describe}";
    }

    /// <summary>Text matching <paramref name="Expression"/> as a whole (described as <paramref name="Description"/>).</summary>
    public sealed record Matching(string Expression, string Description) : TextRule
    {
        /// <summary>The configuration is checked while it is LOADED, before any configured value exists — so a key's own pattern
        /// is bounded by the <c>patterns.matchTimeoutMilliseconds</c> range maximum (the bootstrap ceiling, as the machine layer
        /// itself is read with <c>config.maxLayerBytes</c>' maximum); every other match uses the configured value.</summary>
        private static TimeSpan MatchCeiling => TimeSpan.FromMilliseconds(ConfigKeys.Patterns.MatchTimeoutMilliseconds.Max);

        public override string Describe => Description;

        /// <summary>E7.S0 review S5: .NET's <c>$</c> matches before a final newline, so "Ubuntu\n" passed <c>^…$</c> — the match
        /// must cover the WHOLE value (the expression stays JavaScript-compatible for the extension's schema).</summary>
        public override string Problem(string value) =>
            Regex.Match(value, Expression, RegexOptions.CultureInvariant, MatchCeiling) is { Success: true } m && m.Index == 0 && m.Length == value.Length
                ? string.Empty
                : $"not {Description}";
    }

    /// <summary>Empty, or an absolute path — <c>/…</c>, <c>X:\…</c> or a share <c>\\server\share\…</c> — of at most
    /// <see cref="MaxLength"/> characters, with no control character and no <c>..</c> segment. What a path key accepts BEFORE the
    /// reader of that key checks the filesystem (the base folder's own rules are <c>Archive.BaseFolderRules</c>, plan §15r D7).
    /// A device path (<c>\\?\…</c>, <c>\\.\…</c>) is no share.</summary>
    public sealed record AbsolutePathOrEmpty : TextRule
    {
        public const int MaxLength = 1024;

        public override string Describe => $"empty, or an absolute path (/…, X:\\… or \\\\server\\share\\…) of at most {MaxLength} characters without an empty, . or .. segment";

        public override string Problem(string value) => value.Length == 0 || IsAbsolutePath(value) ? string.Empty : $"not {Describe}";

        private static bool IsAbsolutePath(string value) => IsBounded(value) && HasAbsoluteRoot(value) && !Hosting.PathSpelling.HasBadSegment(value);

        private static bool IsBounded(string value) => value.Length <= MaxLength && !value.Any(char.IsControl);

        private static bool HasAbsoluteRoot(string value) => value.StartsWith('/') || IsDrivePath(value) || IsSharePath(value);

        private static bool IsDrivePath(string value) => value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] == '\\';

        /// <summary><c>\\server\share</c> and more: a server and a share name, neither a device marker.</summary>
        private static bool IsSharePath(string value) =>
            value.StartsWith(@"\\", StringComparison.Ordinal) && value[2..].Split('\\') is [var server, var share, ..] && IsShareName(server, share);

        /// <summary>A server and a share, the server no device marker (<c>\\?\</c>, <c>\\.\</c>).</summary>
        private static bool IsShareName(string server, string share) => server.Length > 0 && share.Length > 0 && server is not ("?" or ".");
    }

    /// <summary>A Windows absolute path on a LOCAL drive (<c>worktrees.roots</c>' members, E19.S3): <c>X:\…</c> — a drive letter, a colon, a
    /// backslash, then at least one folder — of at most <see cref="AbsolutePathOrEmpty.MaxLength"/> characters, no control character, no
    /// <c>/…</c> path, no share (<c>\\server\share</c>), no device path (<c>\\?\…</c>), no empty, <c>.</c> or <c>..</c> segment. Never empty:
    /// an empty list is the empty list, not an empty member. Whether the drive is FIXED and the folder is one is the reader's judgement
    /// (<c>Worktrees.WorktreeRoots</c>), at <c>worktrees roots set</c> and at every scan.</summary>
    public sealed record WindowsLocalPath : TextRule
    {
        public override string Describe => $"a Windows path on a local drive (X:\\…), at most {AbsolutePathOrEmpty.MaxLength} characters, with no share, no device path, no control character and no empty, . or .. segment";

        public override string Problem(string value) => IsLocalDrivePath(value) ? string.Empty : $"not {Describe}";

        private static bool IsLocalDrivePath(string value) =>
            value.Length is >= 3 && value.Length <= AbsolutePathOrEmpty.MaxLength
            && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] == '\\'
            && !value.Contains('/') && !value.Any(char.IsControl)
            && !Hosting.PathSpelling.HasBadSegment(value);
    }

    /// <summary>A Linux folder that the folder walk may measure for the report (<c>walk.repositoryFolders</c>, #256): absolute, not <c>/</c>,
    /// no system folder and nothing in one. One <c>/</c> at the end does not count: <see cref="Named"/> is the path without it. Below
    /// <c>/var</c> is allowed, for repositories live in <c>/var/www</c>, and some systems keep the homes in <c>/var/home</c>. No comma:
    /// the command line and the Settings page separate the members with one.</summary>
    public sealed record LinuxFolder : TextRule
    {
        private static readonly string[] SystemFolders = ["bin", "boot", "dev", "etc", "lib", "lib32", "lib64", "libx32", "proc", "run", "sbin", "sys", "usr"];

        public override string Describe => $"the absolute path of a Linux folder such as /srv/repos, at most {AbsolutePathOrEmpty.MaxLength} characters, with no comma and no backslash, and not / or a system folder";

        /// <summary>The folder as it is judged and walked.</summary>
        public static string Named(string value) => value.Length > 1 && value.EndsWith('/') ? value[..^1] : value;

        public override string Problem(string value) => Named(value) switch
        {
            var path when !path.StartsWith('/') => "it is not an absolute Linux path, which starts with /",
            "/" => "it is the whole file system",
            var path when path.Length > AbsolutePathOrEmpty.MaxLength => $"it is longer than {AbsolutePathOrEmpty.MaxLength} characters",
            var path when path.Any(c => char.IsControl(c) || c is ',' or '\\') => "it holds a comma, a backslash or a control character",
            var path when Hosting.PathSpelling.HasBadSegment(path) => $"it {Hosting.PathSpelling.Says}",
            var path when path == "/var" || SystemFolders.Contains(path.Split('/')[1], StringComparer.Ordinal) => "it is a system folder, or it lies in one",
            _ => string.Empty,
        };
    }

    /// <summary>Empty, or an HTTPS address under the ONE rule the command slot holds too
    /// (<see cref="Processes.Policy.HttpsUrls"/>, PLAN_windows_time_guard.md D2) — <c>clock.referenceUrl</c>. Its own record
    /// rather than <see cref="Matching"/>: a pattern key is read by no daemon code, and this one is the argv of root's curl.</summary>
    public sealed record HttpsUrlOrEmpty : TextRule
    {
        public override string Describe => Processes.Policy.HttpsUrls.Description;

        public override string Problem(string value) => value.Length == 0 || Processes.Policy.HttpsUrls.IsAddress(value) ? string.Empty : $"not {Describe}";
    }

    /// <summary>A user-added MCP server's program file name (<c>mcpServers.programs</c>, plan E14 S2c) — the one rule
    /// <see cref="Mcp.McpUserPrograms"/> holds, so the reader and the validation cannot disagree.</summary>
    public sealed record McpProgramName : TextRule
    {
        public override string Describe => Mcp.McpUserPrograms.Description;

        public override string Problem(string value) => Mcp.McpUserPrograms.Problem(value);

        public override string Outdated(string value) => Mcp.McpUserPrograms.Outdated(value);
    }

    /// <summary>A name pattern of the Windows <c>%TEMP%</c> cleanup's allow-list (<c>temp.allowGlobs</c>, WR-T1) — the one rule
    /// <see cref="Actions.WindowsTemp.TempGlob"/> holds, so the loader and the selection cannot disagree.</summary>
    public sealed record TempGlobName : TextRule
    {
        public override string Describe => Actions.WindowsTemp.TempGlob.Description;

        public override string Problem(string value) => Actions.WindowsTemp.TempGlob.Problem(value);
    }

    /// <summary>A systemd unit name (<c>systemd.ignoredFailedUnits</c>, 2026-10-12): letters, digits and <c>@ : _ . - \</c>, then one of
    /// systemd's unit types — a NAME compared ordinally, never a pattern (no <c>*</c>), so it can only quiet the unit it names.</summary>
    public sealed record SystemdUnitName : TextRule
    {
        private static readonly Matching Shape =
            new(@"^[A-Za-z0-9@:_.\\-]{1,240}\.(service|socket|target|mount|automount|swap|timer|path|slice|scope|device)$", "a systemd unit name such as getty@tty1.service");

        public override string Describe => Shape.Describe;

        public override string Problem(string value) => Shape.Problem(value);
    }
}

/// <summary>Which direction of change of a key is the SAFE one for a root run (plan §15q R1.2): the value a user layer may
/// move a root-effective key towards when its loosening is not trusted.</summary>
public enum SafeDirection
{
    /// <summary>Not root-effective: a display figure, a warning level, a key nothing reads.</summary>
    None,

    /// <summary>A larger number is safer (an older age, a longer keep, a larger size trigger).</summary>
    Higher,

    /// <summary>A smaller number — or an earlier value of a <see cref="TextRule.OneOf"/> — is safer.</summary>
    Lower,

    /// <summary><c>true</c> is safer (<c>dryRun</c>).</summary>
    On,

    /// <summary><c>false</c> is safer (an <c>auto.*</c> switch).</summary>
    Off,

    /// <summary>A subset of the value below is safer (<c>processes.families</c>).</summary>
    Subset,

    /// <summary>A list that holds all of the value below is safer: what is never deleted (<c>wslContainers.keepFiles</c>).</summary>
    Superset,
}

/// <summary>What a key means to a ROOT run (plan §15q R1.2, R1.3, R1.6).</summary>
/// <param name="Safe">The safe direction; <see cref="SafeDirection.None"/> for a key that does not steer root.</param>
/// <param name="TightenOnlyForRoot">Even when the user layer is trusted, a root run takes this key's user value only in the safe
/// direction — root's own audit log is not the user's to steer (R1.6: <c>logging.*</c>).</param>
/// <param name="MachineOnly">Only the machine layer may set it; a user-layer value is ignored with a notice and
/// <c>config set</c> refuses it (the group-B limits on what root reads or waits for, <c>walk.maxEntries</c> among them; <c>archive.baseFolder</c> was one until E9.S0 made its writer the user's own process, plan §15r D1).</param>
/// <param name="DaemonUnused">No daemon code reads it (the extension's own <c>distro</c> / <c>refreshSeconds</c>); kept so a
/// layer that holds it stays valid (§15q Q6).</param>
/// <param name="ZeroIsUnbounded">For a <see cref="SafeDirection.Higher"/> number, 0 means "no limit" — the safest value
/// (<c>logging.retentionDays</c>: 0 disables the sweep).</param>
public sealed record KeyTrust(SafeDirection Safe, bool TightenOnlyForRoot = false, bool MachineOnly = false, bool DaemonUnused = false, bool ZeroIsUnbounded = false)
{
    public static readonly KeyTrust Display = new(SafeDirection.None);

    public static readonly KeyTrust Unused = new(SafeDirection.None, DaemonUnused: true);

    public static readonly KeyTrust Higher = new(SafeDirection.Higher);

    public static readonly KeyTrust Lower = new(SafeDirection.Lower);

    public static readonly KeyTrust Off = new(SafeDirection.Off);

    /// <summary>Whether a value of this key steers what a root run does.</summary>
    public bool RootEffective => Safe != SafeDirection.None || MachineOnly;
}

/// <summary>The safe-direction comparison of plan §15q R1.2 — pure, one place, so the loader and the contract the extension's
/// loosening modal keys on cannot disagree.</summary>
public static class KeySafety
{
    /// <summary>Whether <paramref name="candidate"/> is at least as safe as <paramref name="below"/> (the value the layers under
    /// it produced) for <paramref name="key"/>; always true for a key that is not root-effective.</summary>
    public static bool IsNoLooser(ConfigKey key, ConfigValue candidate, ConfigValue below) => key.Trust.Safe switch
    {
        SafeDirection.Higher or SafeDirection.Lower => Ordered(key, candidate, below),
        SafeDirection.On => candidate is ConfigValue.Bool { Value: true } || candidate == below,
        SafeDirection.Off => candidate is ConfigValue.Bool { Value: false } || candidate == below,
        SafeDirection.Subset => HoldsOnly(candidate, below),
        SafeDirection.Superset => HoldsOnly(below, candidate),
        _ => true,
    };

    /// <summary>Whether every member of <paramref name="members"/> is one of <paramref name="of"/>.</summary>
    private static bool HoldsOnly(ConfigValue members, ConfigValue of) =>
        members is ConfigValue.TextList m && of is ConfigValue.TextList o && m.Values.All(v => o.Values.Contains(v, StringComparer.Ordinal));

    private static bool Ordered(ConfigKey key, ConfigValue candidate, ConfigValue below)
    {
        var (c, b) = (Rank(key, candidate), Rank(key, below));
        return key.Trust.Safe == SafeDirection.Higher ? c >= b : c <= b;
    }

    /// <summary>A number's rank (0 → unbounded where the key says so), or a <see cref="TextRule.OneOf"/> value's index.</summary>
    private static long Rank(ConfigKey key, ConfigValue value) => value switch
    {
        ConfigValue.Int { Value: 0 } when key.Trust.ZeroIsUnbounded => long.MaxValue,
        ConfigValue.Int number => number.Value,
        ConfigValue.Text text when key is ConfigKey.TextKey { Rule: TextRule.OneOf one } => IndexOf(one, text.Value),
        _ => 0,
    };

    private static long IndexOf(TextRule.OneOf rule, string value) => rule.Values.ToList().IndexOf(value);
}
