using System.Text.Json;
using System.Text.RegularExpressions;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Processes;

namespace WslCare.Core.Health;

/// <summary>The installed release and the newest published one.</summary>
/// <param name="Published">When <paramref name="Newest"/> was published; not known when the answer did not say.</param>
public sealed record UpdateCheck(Version Installed, Version Newest, Reading<DateTimeOffset> Published)
{
    public bool IsBehind => Newest > Installed;

    /// <summary>What this machine does about it by itself, decided when the question was asked; null when nobody decided.</summary>
    public Updates.UpdateDecision? Automatic { get; init; }
}

/// <summary>
/// Whether a newer daemon release is published (#257): one unauthenticated question to GitHub in a full run. It says, and
/// installs nothing.
/// </summary>
public static partial class DaemonUpdates
{
    /// <summary>100 is the most GitHub puts into one answer, newest first.</summary>
    public const string ReleasesUrl = "https://api.github.com/repos/oleksandrdubyna88/wsl_care/releases?per_page=100";

    /// <summary>GitHub refuses a request without one, and curl's own names its version: a fixed word says nothing about the machine.</summary>
    public const string UserAgent = "wsl-care";

    private const string TagPrefix = "daemon-v";

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)(\+|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseNumber();

    /// <summary>One GET, hardened as <see cref="HealthCommands.ClockReference"/> is (root runs it): no <c>.curlrc</c>, HTTPS only, no
    /// redirect, a time limit and a size limit.</summary>
    public static ToolCommand Releases
    {
        get
        {
            var seconds = Tuning.Current.Int(ConfigKeys.Update.TimeoutSeconds);
            return new(
                HealthCommands.Curl,
                "curl-daemon-releases",
                [
                    "--disable", "--silent", "--show-error", "--fail", "--max-redirs", "0", "--proto", "=https", "--proto-redir", "=https",
                    "--max-time", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "--user-agent", UserAgent, "--url", ReleasesUrl,
                ],
                TimeSpan.FromSeconds(seconds),
                Tuning.Current.Int(ConfigKeys.Update.OutputCapBytes))
            {
                Summary = "curl (the daemon's published releases)",
            };
        }
    }

    /// <param name="installed">The version this build is stamped with; the <c>+commit</c> the SDK appends does not count.</param>
    public static async Task<Reading<UpdateCheck>> AskAsync(ICommandRunner runner, string installed, CancellationToken cancellationToken)
    {
        if (!Tuning.Current.Config.Bool(ConfigKeys.Update.Check))
        {
            return Reading.Missing<UpdateCheck>("update.check was off in the last full run; \"sudo wsl-care collect\" asks now");
        }

        return await AskNowAsync(runner, installed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The question itself, whatever <c>update.check</c> says about full runs: a person asked for an update.</summary>
    public static async Task<Reading<UpdateCheck>> AskNowAsync(ICommandRunner runner, string installed, CancellationToken cancellationToken) =>
        ReleaseNumber().Match(installed) is { Success: true } number && Version.TryParse(number.Groups[1].Value, out var version)
            ? (await ToolAnswers.RunAsync(runner, Releases, cancellationToken).ConfigureAwait(false)).Bind(answer => Judge(answer, version))
            : Reading.Missing<UpdateCheck>("this build has no release version");

    /// <summary>The highest daemon release of the answer, by number and not by place. Only the 100 releases listed first
    /// are looked at: this repository numbers its releases in the order it publishes them, so a higher one is not behind those.</summary>
    private static Reading<UpdateCheck> Judge(string answer, Version installed)
    {
        try
        {
            using var document = JsonDocument.Parse(answer);
            var newest = document.RootElement.EnumerateArray().Select(r => (Version: DaemonVersion(r), Release: r)).Where(r => r.Version is not null).OrderByDescending(r => r.Version).FirstOrDefault();
            return newest.Version is not { } version
                ? Reading.Missing<UpdateCheck>("the list of releases names no daemon release")
                : Reading.Of(new UpdateCheck(installed, version, PublishedAt(newest.Release)));
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Reading.Missing<UpdateCheck>($"the list of releases could not be read: {unreadable.Message}");
        }
    }

    private static Version? DaemonVersion(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString() ?? string.Empty;
        var isPublic = !release.GetProperty("draft").GetBoolean() && !release.GetProperty("prerelease").GetBoolean();
        var number = tag.StartsWith(TagPrefix, StringComparison.Ordinal) ? tag[TagPrefix.Length..] : string.Empty;
        return isPublic && !number.Contains('+') && ReleaseNumber().IsMatch(number) && Version.TryParse(number, out var version) ? version : null;
    }

    private static Reading<DateTimeOffset> PublishedAt(JsonElement release) =>
        release.TryGetProperty("published_at", out var at) && at.ValueKind == JsonValueKind.String && at.TryGetDateTimeOffset(out var instant)
            ? Reading.Of(instant)
            : Reading.Missing<DateTimeOffset>("the answer does not say when it was published");
}
