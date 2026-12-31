using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Health;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;

namespace WslCare.Core.Updates;

/// <summary>What an update reaches the machine through.</summary>
/// <param name="Installed">The version of this program, as <c>--version</c> prints it.</param>
public sealed record UpdateContext(LinuxHostPaths Paths, IFileSystem Files, ICommandRunner Commands, TimeProvider Clock, ConfigLoadResult Loaded, string Installed)
{
    public UpdateLayout Layout { get; } = new(Paths);

    /// <summary>What the downloaded GitHub CLI must hash to.</summary>
    public string GhSha256 { get; init; } = UpdateSource.GhSha256;

    /// <summary>Hears which step begins; a person at a terminal sees it.</summary>
    public Action<string> Say { get; init; } = static _ => { };

    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = static (delay, token) => Task.Delay(delay, token);

    /// <summary>Runs one command whose failure ends the update.</summary>
    internal async Task<string> MustAsync(ToolCommand command, CancellationToken cancellationToken) =>
        Must(await ToolAnswers.RunAsync(Commands, command, cancellationToken).ConfigureAwait(false));

    internal static T Must<T>(Reading<T> reading) => reading is Reading<T>.Available { Value: var value } ? value : throw new UpdateStoppedException(reading.ReasonOrEmpty);

    internal static void Must(DeletionVerdict verdict)
    {
        if (verdict is DeletionVerdict.Refused refused)
        {
            throw new UpdateStoppedException(refused.Reason);
        }
    }
}

/// <summary>A step of an update could not be done. Every part of the update throws it; <see cref="UpdateRun"/> catches it, so from any step
/// there is one way out, and <see cref="UpdatePackage"/> does where another attestation may still pass.</summary>
public sealed class UpdateStoppedException(string message) : Exception(message);
