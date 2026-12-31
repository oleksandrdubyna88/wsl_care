using System.Text.Json;

using WslCare.Core.Collectors;
using WslCare.Core.Config;
using WslCare.Core.Doctor;
using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Json;
using WslCare.Core.Records;

using static WslCare.Core.Updates.UpdateContext;

namespace WslCare.Core.Updates;

/// <summary>How a call of <c>update run</c> or <c>update recover</c> ended: one of <see cref="UpdateRecord"/>'s outcomes, or nothing was done.</summary>
public sealed record UpdateResult(string Outcome, string Reason)
{
    public const string Nothing = "nothing";

    /// <summary>Another run holds the run lock; the next full run starts the update again.</summary>
    public const string Busy = "busy";
}

/// <summary>
/// One update of the daemon by itself (#257): choose, download, prove, try the new program beside the old one, and only then replace. The
/// OLD program stays in control until the new one has answered, and puts itself back when it has not.
/// </summary>
public sealed class UpdateRun(UpdateContext context)
{
    private const long NeededBytes = 512L * 1024 * 1024;

    /// <summary>How long the new version may take to become healthy: the follower writes its first line, the timers settle.</summary>
    private static readonly TimeSpan HealthLimit = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HealthPause = TimeSpan.FromSeconds(5);

    /// <summary>How long a recovery waits for a run in flight.</summary>
    private static readonly TimeSpan RecoverWait = TimeSpan.FromMinutes(10);

    private readonly UpdateLayout _layout = context.Layout;
    private readonly IFileSystem _files = context.Files;
    private readonly UpdateInstallation _installation = new(context);

    public async Task<UpdateDecision> NextAsync(bool byHand, CancellationToken cancellationToken) => UpdateChoice.Decide(
        await DaemonUpdates.AskAsync(context.Commands, context.Installed, cancellationToken).ConfigureAwait(false),
        context.Loaded.Config,
        UpdateFiles.Read(_files, _layout.Record, WslCareJsonContext.Default.UpdateRecord),
        context.Clock.GetUtcNow(),
        byHand);

    public async Task<UpdateResult> RunAsync(bool byHand, CancellationToken cancellationToken)
    {
        // An update that was cut ends first, and alone: this process may be the version that is taken back.
        if (_files.FileExists(_layout.Marker))
        {
            return await RecoverAsync(cancellationToken).ConfigureAwait(false);
        }

        var next = await NextAsync(byHand, cancellationToken).ConfigureAwait(false);
        if (next.Install is null)
        {
            return new(UpdateResult.Nothing, next.Reason);
        }

        var version = next.Install.ToString();
        try
        {
            Clear();
            _files.CreateDirectory(_layout.Work);
            CheckSpace();
            var release = await new UpdatePackage(context).FetchAsync(version, cancellationToken).ConfigureAwait(false);
            await TryNewProgramAsync(release, version, cancellationToken).ConfigureAwait(false);
            return await InstallAsync(release, version, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsStop(e))
        {
            return End(UpdateRecord.Failed, version, e.Message);
        }
        finally
        {
            Clear();
        }
    }

    /// <summary>Puts the old files back when an update was cut between its first replaced file and its outcome.</summary>
    public async Task<UpdateResult> RecoverAsync(CancellationToken cancellationToken)
    {
        if (await RunLock.TakeAsync(context.Paths, _files, RecoverWait, cancellationToken).ConfigureAwait(false) is not ExclusiveLock.Held held)
        {
            return new(UpdateResult.Busy, "a run holds the run lock");
        }

        using (held.Handle)
        {
            // Read under the lock: the update that wrote it may have ended while this call waited.
            return !_files.FileExists(_layout.Marker) ? new(UpdateResult.Nothing, "no update was cut")
                : UpdateFiles.Read(_files, _layout.Marker, WslCareJsonContext.Default.UpdateMarker) is { } marker ? await TakeBackAsync(marker, "it was cut before its outcome was known").ConfigureAwait(false)
                : new(UpdateRecord.Failed, $"{_layout.Marker} could not be read; install the daemon again");
        }
    }

    /// <summary>The new program starts here at all, is the version it should be, and accepts the configuration that is in force.</summary>
    private async Task TryNewProgramAsync(ReleaseFiles release, string version, CancellationToken cancellationToken)
    {
        Must(_files.WriteProgramAtomically(_layout.Staged, release.Program, _layout.ProductScope));
        var answered = (await context.MustAsync(UpdateCommands.StagedVersion, cancellationToken).ConfigureAwait(false)).Trim();
        if (!IsVersion(answered, version))
        {
            throw new UpdateStoppedException($"the new program calls itself {answered} and not {version}");
        }

        var doctor = Report(await context.MustAsync(UpdateCommands.StagedDoctor, cancellationToken).ConfigureAwait(false));
        if (doctor.ObserveOnly && !context.Loaded.IsObserveOnly)
        {
            throw new UpdateStoppedException("the new program does not accept this machine's configuration");
        }
    }

    private async Task<UpdateResult> InstallAsync(ReleaseFiles release, string version, CancellationToken cancellationToken)
    {
        if (RunLock.TryTake(context.Paths, _files) is not ExclusiveLock.Held held)
        {
            return new(UpdateResult.Busy, $"release {version} is ready and a run is in flight; the next full run tries again");
        }

        using (held.Handle)
        {
            var before = await ToolAnswers.RunAsync(context.Commands, UpdateCommands.InstalledDoctor, cancellationToken).ConfigureAwait(false);
            var mustBeHealthy = before is Reading<string>.Available { Value: var old } && Report(old).Healthy;
            var marker = _installation.Save(release, context.Installed, version);
            try
            {
                await _installation.PlaceAsync(release).ConfigureAwait(false);
                await CheckAsync(version, mustBeHealthy, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (IsStop(e) || e is OperationCanceledException)
            {
                return await TakeBackAsync(marker, e is OperationCanceledException ? "it was stopped" : e.Message).ConfigureAwait(false);
            }

            return End(UpdateRecord.Installed, version, string.Empty);
        }
    }

    /// <summary>The installed program answers as the new version, and is healthy when the old one was.</summary>
    private async Task CheckAsync(string version, bool mustBeHealthy, CancellationToken cancellationToken)
    {
        var started = context.Clock.GetTimestamp();
        while (true)
        {
            var problem = Problem(await ToolAnswers.RunAsync(context.Commands, UpdateCommands.InstalledDoctor, cancellationToken).ConfigureAwait(false), version, mustBeHealthy);
            if (problem.Length == 0)
            {
                return;
            }

            if (context.Clock.GetElapsedTime(started) >= HealthLimit)
            {
                throw new UpdateStoppedException(problem);
            }

            await context.Wait(HealthPause, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string Problem(Reading<string> answer, string version, bool mustBeHealthy)
    {
        if (answer is not Reading<string>.Available { Value: var text })
        {
            return answer.ReasonOrEmpty;
        }

        var report = Report(text);
        return !report.Versions.Any(v => v.Component == Processes.SelfBinary.Name && IsVersion(v.Version ?? string.Empty, version)) ? $"the installed program does not answer as {version}"
            : mustBeHealthy && !report.Healthy ? $"doctor is not healthy: {string.Join("; ", report.Checks.Where(c => c.State == DoctorRun.Problem).Select(c => $"{c.Id}: {c.Detail}"))}"
            : string.Empty;
    }

    private async Task<UpdateResult> TakeBackAsync(UpdateMarker marker, string reason)
    {
        try
        {
            await _installation.RestoreAsync(marker).ConfigureAwait(false);
        }
        catch (Exception e) when (IsStop(e))
        {
            // The marker stays, so the next start of the machine tries again.
            return new(UpdateRecord.Failed, $"the update to {marker.To} failed ({reason}) and the old files could not be put back: {e.Message}");
        }

        return End(UpdateRecord.RolledBack, marker.To, reason, marker.From);
    }

    private UpdateResult End(string outcome, string version, string reason, string? from = null)
    {
        _installation.Finish(new(SchemaVersion.Current, context.Clock.GetUtcNow(), from ?? context.Installed, version, outcome, reason));
        return new(outcome, reason);
    }

    private void CheckSpace()
    {
        if (_files.MeasureVolume(_layout.Product) is VolumeReadResult.Measured { AvailableBytes: < NeededBytes and var free })
        {
            throw new UpdateStoppedException($"only {free / (1024 * 1024)} MiB are free and an update needs {NeededBytes / (1024 * 1024)}");
        }
    }

    private void Clear()
    {
        if (_files.DirectoryExists(_layout.Work))
        {
            Must(_files.DeleteDirectory(_layout.Work, _layout.ProductScope));
        }
    }

    /// <summary><c>0.9.0</c> or <c>0.9.0+commit</c>.</summary>
    private static bool IsVersion(string answered, string version) => answered == version || answered.StartsWith(version + "+", StringComparison.Ordinal);

    private static DoctorReport Report(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WslCareJsonContext.Default.DoctorReport) ?? throw new UpdateStoppedException("doctor answered nothing");
        }
        catch (JsonException e)
        {
            throw new UpdateStoppedException($"doctor's answer could not be read: {e.Message}");
        }
    }

    private static bool IsStop(Exception e) => e is UpdateStoppedException or IOException or UnauthorizedAccessException;
}
