using System.Globalization;

namespace WslCare.Core.Processes.Policy;

/// <summary>
/// What one variable argument of a <see cref="CommandTemplate"/> may be — a closed set of shapes, each a validator that
/// accepts a value only when it is EXACTLY that shape (plan §15 #1: the argv is built in code, never from user text).
/// </summary>
/// <remarks>
/// <para>Every shape but <see cref="OneOf"/> and <see cref="Prefixed"/> refuses a value that starts with <c>-</c>, so a
/// slot can never become an option (<c>--all</c>, <c>-f</c>); and every shape refuses control characters, so a value can
/// never carry a newline, a NUL or an escape. A shape that is not one of these records does not exist: a new kind of
/// argument is a new record here, reviewed, never a free-text escape hatch.</para>
/// </remarks>
public abstract record SlotKind
{
    private SlotKind()
    {
    }

    /// <summary>Whether <paramref name="value"/> is exactly this shape.</summary>
    public abstract bool Accepts(string value);

    /// <summary>The shape as a person reads it in a refusal or the docs.</summary>
    public abstract string Describe { get; }

    /// <summary>A decimal integer in [<paramref name="Min"/>, <paramref name="Max"/>], then <paramref name="Suffix"/>
    /// (<c>30d</c> for <c>--vacuum-time=30d</c>). Digits only — no sign, no spaces, no leading zero but 0 itself.</summary>
    public sealed record Number(long Min, long Max, string Suffix = "") : SlotKind
    {
        public override bool Accepts(string value) => value.EndsWith(Suffix, StringComparison.Ordinal) && InRange(value[..^Suffix.Length]);

        private bool InRange(string digits) =>
            IsCanonicalDigits(digits) && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= Min && n <= Max;

        public override string Describe => $"<{Min}..{Max}>{Suffix}";

        private static bool IsCanonicalDigits(string digits) =>
            digits.Length is > 0 and <= 19 && digits.All(char.IsAsciiDigit) && (digits.Length == 1 || digits[0] != '0');
    }

    /// <summary><c>@</c> and unix seconds (<c>journalctl --since @1790948334</c>).</summary>
    public sealed record UnixSeconds : SlotKind
    {
        private static readonly Number Seconds = new(0, 99_999_999_999);

        public override bool Accepts(string value) => value.StartsWith('@') && Seconds.Accepts(value[1..]);

        public override string Describe => "@<unix-seconds>";
    }

    /// <summary>A UTC instant to the second, <c>yyyy-MM-ddTHH:mm:ssZ</c> (<c>docker events --since</c>).</summary>
    public sealed record Rfc3339Utc : SlotKind
    {
        public override bool Accepts(string value) =>
            value.Length == 20 && DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _);

        public override string Describe => "<yyyy-MM-ddTHH:mm:ssZ>";
    }

    /// <summary>One to <paramref name="MaxCount"/> values of <paramref name="Length"/> lowercase hex digits, joined by commas, none
    /// twice — the archive's entry ids after <c>archive restore --entry</c> (plan §15r E9.S4; its count bounded so the one argument
    /// stays far below the kernel's per-argument limit, the S4 plan round's finding 0).</summary>
    public sealed record HexList(int Length, int MaxCount) : SlotKind
    {
        private static readonly char[] Comma = [','];

        public override bool Accepts(string value)
        {
            var parts = value.Split(Comma);
            return parts.Length <= MaxCount && parts.All(new Hex(Length).Accepts) && parts.Distinct(StringComparer.Ordinal).Count() == parts.Length;
        }

        public override string Describe => $"<hex{Length}>[,<hex{Length}>...]{{1..{MaxCount}}}";
    }

    /// <summary>A run id in its canonical spelling (<see cref="Records.RunId"/>) — what <c>archive run --run-id</c> carries.</summary>
    public sealed record RunIdText : SlotKind
    {
        public override bool Accepts(string value) => Records.RunId.TryParse(value) is { } parsed && parsed.Text == value;

        public override string Describe => "<runId>";
    }

    /// <summary>Exactly <paramref name="Length"/> lowercase hex digits — a full Docker object id, an anonymous volume's name.</summary>
    public sealed record Hex(int Length) : SlotKind
    {
        public override bool Accepts(string value) => value.Length == Length && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

        public override string Describe => $"<hex{Length}>";
    }

    /// <summary>A systemd unit name: letters, digits and <c>@ _ . : -</c>, not starting with <c>-</c>, ending in a unit type —
    /// or, with <paramref name="TypeRequired"/> false, a bare service name (<c>journalctl --unit=systemd-resolved</c>).</summary>
    public sealed record UnitName(bool TypeRequired = true) : SlotKind
    {
        private static readonly string[] Types = [".service", ".timer", ".socket", ".target", ".mount", ".path"];

        public override bool Accepts(string value) =>
            Checks.All(value, v => v.Length is > 0 and <= 128, v => char.IsAsciiLetterOrDigit(v[0]), v => v.All(IsUnitChar), HasType);

        private static bool IsUnitChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '@' or '_' or '.' or ':' or '-';

        private bool HasType(string value) => !TypeRequired || Types.Any(t => value.EndsWith(t, StringComparison.Ordinal) && value.Length > t.Length);

        public override string Describe => TypeRequired ? "<unit>" : "<unit or service name>";
    }

    /// <summary>The template unit's instance for ONE run, and nothing else: exactly <c>wsl-care-act@&lt;runId&gt;.service</c>,
    /// the run id in its canonical spelling (plan §15j B2, M4: the closed unit slot of <c>systemctl start / stop / show</c>).
    /// Any other unit — <c>ssh.service</c>, <c>wsl-care-events.service</c>, an id with a leading zero, a path — is refused.</summary>
    public sealed record ActUnit : SlotKind
    {
        public const string Prefix = "wsl-care-act@";
        public const string Suffix = ".service";

        public static string Of(Records.RunId runId) => Prefix + runId.Text + Suffix;

        public override bool Accepts(string value) =>
            value.StartsWith(Prefix, StringComparison.Ordinal) && value.EndsWith(Suffix, StringComparison.Ordinal) && value.Length > Prefix.Length + Suffix.Length
            && Records.RunId.TryParse(value[Prefix.Length..^Suffix.Length]) is not null;

        public override string Describe => Prefix + "<runId>" + Suffix;
    }

    /// <summary>One of the product's own units: <c>wsl-care.service</c>, <c>wsl-care-act@.service</c>, a unit of a newer release. No
    /// instance and no path (#257).</summary>
    public sealed record OwnUnit : SlotKind
    {
        public override bool Accepts(string value) => Updates.ReleaseFiles.IsUnitName(value);

        public override string Describe => "<unit of wsl-care>";
    }

    /// <summary>An address an update reads (<see cref="Updates.UpdateSource.IsAddress"/>): a release file of this repository, its
    /// attestations, the pinned GitHub CLI.</summary>
    public sealed record UpdateAddress : SlotKind
    {
        public override bool Accepts(string value) => Updates.UpdateSource.IsAddress(value);

        public override string Describe => "<address of a release>";
    }

    /// <summary>The release workflow of this repository at a daemon tag: the builder that an update accepts.</summary>
    public sealed record ReleaseIdentity : SlotKind
    {
        public override bool Accepts(string value) => Updates.UpdateSource.IsIdentity(value);

        public override string Describe => "<release workflow at a daemon tag>";
    }

    /// <summary>A POSIX account name (<c>[a-z_][a-z0-9_-]{0,31}</c>) — the target user of <c>runuser -u</c>.</summary>
    public sealed record UserName : SlotKind
    {
        public override bool Accepts(string value) =>
            Checks.All(value, v => v.Length is > 0 and <= 32, v => char.IsAsciiLetterLower(v[0]) || v[0] == '_', v => v.All(IsNameChar));

        private static bool IsNameChar(char c) => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-';

        public override string Describe => "<user>";
    }

    /// <summary>A snap's name as snapd allows it: lowercase letters, digits and inner hyphens, at most 40 characters, at
    /// least one letter, never starting or ending with <c>-</c> nor holding <c>--</c> (A9's <c>snap remove &lt;name&gt;</c>, E3.S2).</summary>
    public sealed record SnapName : SlotKind
    {
        public override bool Accepts(string value) =>
            Checks.All(
                value,
                v => v.Length is > 0 and <= 40,
                v => v.All(IsSnapChar),
                v => v.Any(char.IsAsciiLetterLower),
                v => v[0] != '-' && v[^1] != '-',
                v => !v.Contains("--", StringComparison.Ordinal));

        private static bool IsSnapChar(char c) => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-';

        public override string Describe => "<snap>";
    }

    /// <summary>Plain text of at most <paramref name="MaxLength"/> characters — ASCII letters, digits, space and
    /// <c>| . _ : -</c> only, not starting with <c>-</c>: a journal search pattern after <c>--grep=</c>. No <c>/</c>,
    /// <c>~</c>, <c>=</c>, <c>$</c>, quote or separator, so it can be neither a path, nor a setting, nor a second
    /// command. Never used for a name or anything a write acts on.</summary>
    public sealed record Text(int MaxLength) : SlotKind
    {
        public override bool Accepts(string value) =>
            Checks.All(value, v => v.Length > 0, v => v.Length <= MaxLength, v => v[0] != '-', v => v.All(IsTextChar));

        private static bool IsTextChar(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '|' or '.' or '_' or ':' or '-';

        public override string Describe => $"<plain text, at most {MaxLength}>";
    }

    /// <summary>An HTTPS address under <see cref="HttpsUrls.Pattern"/> — the clock reference's <c>curl --url</c>, and the same
    /// rule its configuration key holds (one road in).</summary>
    public sealed record HttpsUrl : SlotKind
    {
        public override bool Accepts(string value) => HttpsUrls.IsAddress(value);

        public override string Describe => "<https-url>";
    }

    /// <summary>
    /// EXACTLY the Windows disk script (E15.S1) as the configuration in force builds it
    /// (<see cref="Health.WindowsDiskCommands.Script"/>) — one value, never a family: it is a slot only because its two integers
    /// (<c>disk.eventsSinceDays</c>, <c>disk.eventsMaxRead</c>) are configuration, and a literal would freeze the defaults when
    /// the catalogue is first read (the clock reference's reason, <see cref="ReadCommandTemplates.ClockReference"/>).
    /// </summary>
    public sealed record WindowsDiskScript : SlotKind
    {
        public override bool Accepts(string value) => string.Equals(value, Health.WindowsDiskCommands.Script, StringComparison.Ordinal);

        public override string Describe => "<the fixed Windows disk script>";
    }

    /// <summary>
    /// One path RELATIVE to the working directory the command runs in (E19.S4: a build folder's name for git to be asked about) —
    /// <c>/</c>-separated, at most one trailing <c>/</c>, at most 260 characters, and never anything git or Windows could read as more than
    /// a literal name: no leading <c>-</c>, no rooted or drive path, no backslash at all, no empty, <c>.</c> or <c>..</c> segment, no glob
    /// character (<c>* ? [</c>), no pathspec magic (<c>:</c>, so no <c>:(</c>), no character Windows forbids in a name (<c>" &lt; &gt; |</c>), no
    /// control character. Non-ASCII letters are fine. Git is asked with <c>check-ignore</c>, which refuses <c>--literal-pathspecs</c>, so THIS
    /// shape is what makes a name a literal.
    /// </summary>
    public sealed record RelativeName : SlotKind
    {
        private static readonly char[] Forbidden = ['*', '?', '[', ':', '\\', '"', '<', '>', '|'];

        /// <summary>Whole names that are a destructive git word. A candidate is never called one, and refusing them keeps every instance of the
        /// git templates clear of <c>worktree prune</c> and <c>clean</c> however the names are combined (the template property found the combination).</summary>
        private static readonly string[] GitWords = ["clean", "prune", "worktree"];

        public override bool Accepts(string value) =>
            Checks.All(value, v => v.Length is > 0 and <= 260, v => v[0] != '-' && v[0] != '/', v => v.All(c => !char.IsControl(c)), v => v.IndexOfAny(Forbidden) < 0, HasOnlyPlainSegments, IsNoGitWord);

        private static bool IsNoGitWord(string value) => !IsGitWord(value);

        /// <summary>Whether the whole name (a trailing <c>/</c> aside) is one of the words the never-list refuses as an argument of git.</summary>
        public static bool IsGitWord(string name) => GitWords.Contains(name.TrimEnd('/'), StringComparer.OrdinalIgnoreCase);

        private static bool HasOnlyPlainSegments(string value) =>
            (value.EndsWith('/') ? value[..^1] : value).Split('/').All(segment => segment.Length > 0 && segment is not ("." or ".."));

        public override string Describe => "<relative name>";
    }

    /// <summary>
    /// A Windows drive path (<c>X:\…</c> or <c>X:/…</c>, at most 1 024 characters, no empty, <c>.</c> or <c>..</c> segment, no control
    /// character, none of <c>* ? " &lt; &gt; |</c>, no colon but the drive's) — the repository an orphan's <c>.git</c> file pointed at, for
    /// <c>git --git-dir=</c>. The slot holds the SHAPE; that the path is the one the classifier read from a <c>.git</c> file under a
    /// configured root is the caller's to prove (the policy sees an argument, not where it came from).
    /// </summary>
    public sealed record AdminFolder : SlotKind
    {
        private static readonly char[] Forbidden = ['*', '?', '"', '<', '>', '|'];

        public override bool Accepts(string value) =>
            Checks.All(value, v => v.Length is > 3 and <= Config.TextRule.AbsolutePathOrEmpty.MaxLength, IsDrivePath, v => v.All(c => !char.IsControl(c)), v => v.IndexOfAny(Forbidden) < 0, v => v.IndexOf(':', 2) < 0, v => !Hosting.PathSpelling.HasBadSegment(v));

        private static bool IsDrivePath(string value) => char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/';

        public override string Describe => "<admin folder: a drive path>";
    }

    /// <summary>The name of an account's own session of WSL containers: <c>wslc-cli-</c> and the account's name. Never the session of an
    /// elevated caller (<c>wslc-cli-admin-…</c>).</summary>
    public sealed record WslcSession : SlotKind
    {
        public const string Prefix = "wslc-cli-";

        private const string Elevated = Prefix + "admin-";

        public override bool Accepts(string value) =>
            Checks.All(
                value,
                v => v.StartsWith(Prefix, StringComparison.Ordinal) && !v.StartsWith(Elevated, StringComparison.OrdinalIgnoreCase),
                v => v.Length > Prefix.Length && v.Length <= Prefix.Length + 104,
                v => v[^1] != ' ' && v.Skip(Prefix.Length).All(IsNameChar));

        private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or ' ';

        public override string Describe => Prefix + "<account>";
    }

    /// <summary>A volume of WSL containers that a person can name (<see cref="WslContainers.WslcPlaces.IsVolumeName"/>).</summary>
    public sealed record VolumeName : SlotKind
    {
        public override bool Accepts(string value) => WslContainers.WslcPlaces.IsVolumeName(value);

        public override string Describe => "<volume>";
    }

    /// <summary>The folder of the files of such a volume, inside the session.</summary>
    public sealed record VolumeFolder : SlotKind
    {
        public override bool Accepts(string value) => WslContainers.WslcPlaces.VolumeOf(value) is not null;

        public override string Describe => "<folder of a volume>";
    }

    /// <summary>One file in such a folder, as a pattern that only its own name matches (<see cref="WslContainers.WslcPlaces.PatternOf"/>).</summary>
    public sealed record VolumeFile : SlotKind
    {
        public override bool Accepts(string value) => WslContainers.WslcPlaces.VolumeOfPattern(value) is not null;

        public override string Describe => "<file of a volume>";
    }

    /// <summary>One of a fixed set of values, compared exactly.</summary>
    public sealed record OneOf(IReadOnlyList<string> Values) : SlotKind
    {
        public override bool Accepts(string value) => Values.Contains(value, StringComparer.Ordinal);

        public override string Describe => "{" + string.Join('|', Values) + "}";
    }

    /// <summary>A fixed prefix, then a value of <paramref name="Inner"/> (<c>--unit=&lt;unit&gt;</c>).</summary>
    public sealed record Prefixed(string Prefix, SlotKind Inner) : SlotKind
    {
        public override bool Accepts(string value) => value.StartsWith(Prefix, StringComparison.Ordinal) && Inner.Accepts(value[Prefix.Length..]);

        public override string Describe => Prefix + Inner.Describe;
    }

    /// <summary>A value any of <paramref name="Kinds"/> accepts.</summary>
    public sealed record AnyOf(IReadOnlyList<SlotKind> Kinds) : SlotKind
    {
        public override bool Accepts(string value) => Kinds.Any(k => k.Accepts(value));

        public override string Describe => string.Join(" | ", Kinds.Select(k => k.Describe));
    }
}
