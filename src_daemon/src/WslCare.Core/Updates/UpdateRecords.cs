using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Json;

namespace WslCare.Core.Updates;

/// <summary><c>update.json</c>: how the last update ended.</summary>
/// <param name="Outcome">One of <see cref="Installed"/>, <see cref="Failed"/>, <see cref="RolledBack"/>.</param>
public sealed record UpdateRecord(int SchemaVersion, DateTimeOffset At, string From, string To, string Outcome, string Reason)
{
    public const string Installed = "installed";

    /// <summary>It ended before any installed file was replaced.</summary>
    public const string Failed = "failed";

    /// <summary>The new version did not work and the old one was put back.</summary>
    public const string RolledBack = "rolledBack";
}

/// <summary><c>update-pending.json</c>: what was replaced, so that a cut update can be undone.</summary>
public sealed record UpdateMarker(int SchemaVersion, DateTimeOffset At, string From, string To, IReadOnlyList<ReplacedFile> Files);

/// <param name="Path">The installed file.</param>
/// <param name="Saved">Its copy under <c>previous</c>; empty when the file did not exist before the update.</param>
public sealed record ReplacedFile(string Path, string Saved);

/// <summary>What <c>status --json</c> says about updates of this machine's daemon.</summary>
/// <param name="Automatic">Whether this machine installs new versions by itself.</param>
/// <param name="Last">The last update, when there was one.</param>
public sealed record UpdateReport(bool Automatic, int MinAgeHours, UpdateRecord? Last)
{
    public static UpdateReport From(UpdateLayout layout, IFileSystem files, EffectiveConfig config) =>
        new(config.Bool(ConfigKeys.Update.Check) && config.Bool(ConfigKeys.Update.Auto), config.Int(ConfigKeys.Update.MinAgeHours), UpdateFiles.Read(files, layout.Record, WslCareJsonContext.Default.UpdateRecord));
}

/// <summary><c>update next --json</c>.</summary>
/// <param name="Install">The version that would be installed now; absent when none would.</param>
public sealed record UpdateDecisionReport(int SchemaVersion, string Installed, string? Install, bool Waiting, string Reason);

/// <summary>The two small state files of an update.</summary>
public static class UpdateFiles
{
    /// <summary>The file's content, or null when it is missing or is not what this product writes.</summary>
    public static T? Read<T>(IFileSystem files, string path, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return files.ReadStateFile(path, ConfigKeys.Update.StateFileBytes) is FileReadResult.Content content ? JsonSerializer.Deserialize(content.Bytes, type) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
