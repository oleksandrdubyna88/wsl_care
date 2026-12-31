using System.Text;
using System.Text.Json;

using WslCare.Core.Files;
using WslCare.Core.Health;
using WslCare.Core.Json;
using WslCare.Core.Processes;
using WslCare.Core.Systemd;

using static WslCare.Core.Updates.UpdateContext;

namespace WslCare.Core.Updates;

/// <summary>
/// Replaces the installed program and its units, and puts the old ones back (#257). The configuration is never touched. The caller holds the
/// run lock from the first copy to the outcome.
/// </summary>
public sealed class UpdateInstallation(UpdateContext context)
{
    private const string OwnUnit = "wsl-care-update.service";
    private const string RecoverUnit = "wsl-care-recover.service";
    private const int MaxUnitBytes = 1024 * 1024;

    /// <summary>The exits of <c>units dropin</c> that mean "none", as <c>install.sh</c> reads them.</summary>
    private const int NoDropIn = 2;
    private const int ConfigurationInError = 78;

    private readonly UpdateLayout _layout = context.Layout;
    private readonly IFileSystem _files = context.Files;

    /// <summary>Copies every file that the update replaces, then writes the marker: from here on a cut update is undone.</summary>
    public UpdateMarker Save(ReleaseFiles release, string from, string to)
    {
        _files.CreateDirectory(_layout.Previous);
        var units = release.Units.Keys.Union(InstalledUnits()).Order(StringComparer.Ordinal).ToList();
        var replaced = new List<ReplacedFile> { Copy(_layout.Installed, _layout.PreviousProgram) };
        replaced.AddRange(units.Select(u => Copy(UnitFile(u), Saved(u))));
        replaced.AddRange(units.Select(u => Copy(DropInFile(u), Saved(u + ".conf"))));
        var marker = new UpdateMarker(SchemaVersion.Current, context.Clock.GetUtcNow(), from, to, replaced);
        Must(_files.WriteFileAtomically(_layout.Marker, JsonSerializer.SerializeToUtf8Bytes(marker, WslCareJsonContext.Default.UpdateMarker), _layout.StateScope));
        return marker;
    }

    public async Task PlaceAsync(ReleaseFiles release)
    {
        var before = InstalledUnits().ToHashSet(StringComparer.Ordinal);
        Must(_files.WriteProgramAtomically(_layout.Installed, release.Program, _layout.ProductScope));
        foreach (var (unit, content) in release.Units)
        {
            Must(_files.WriteFileAtomically(UnitFile(unit), content, _layout.UnitScope));
        }

        foreach (var unit in release.Units.Keys)
        {
            await PlaceDropInAsync(unit).ConfigureAwait(false);
        }

        await context.MustAsync(UpdateCommands.ReloadUnits, CancellationToken.None).ConfigureAwait(false);
        // A unit that was here before keeps the state its administrator left it in.
        var (later, now) = release.Enabled(except: before);
        if (later.Count > 0)
        {
            await context.MustAsync(UpdateCommands.Enable(later), CancellationToken.None).ConfigureAwait(false);
        }

        if (now.Count > 0)
        {
            await context.MustAsync(UpdateCommands.EnableNow(now), CancellationToken.None).ConfigureAwait(false);
        }

        await context.MustAsync(UpdateCommands.RestartFollower, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Removes the units that this release no longer has. After the outcome is written, so nothing of it needs a way back: what fails
    /// here is tried again by the next update. The update's own two units stay, one of them is running this.</summary>
    public async Task RetireAsync(ReleaseFiles release)
    {
        try
        {
            await RemoveRetiredAsync(release).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            context.Say($"a unit that this release no longer has could not be removed: {e.Message}");
        }
    }

    private async Task RemoveRetiredAsync(ReleaseFiles release)
    {
        var retired = InstalledUnits().Except(release.Units.Keys).Where(u => u is not (OwnUnit or RecoverUnit)).ToList();
        if (retired.Count == 0)
        {
            return;
        }

        _ = await ToolAnswers.RunAsync(context.Commands, UpdateCommands.Disable(retired), CancellationToken.None).ConfigureAwait(false);
        foreach (var file in retired.SelectMany(u => new[] { UnitFile(u), DropInFile(u) }).Where(_files.FileExists))
        {
            _ = _files.DeleteFile(file, _layout.UnitScope);
        }

        _ = await ToolAnswers.RunAsync(context.Commands, UpdateCommands.ReloadUnits, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The NEW program says what a unit's drop-in holds, or that this unit has none: then an old drop-in goes.</summary>
    private async Task PlaceDropInAsync(string unit)
    {
        var command = UpdateCommands.DropIn(unit);
        var outcome = await context.Commands.RunAsync(command.ToRequest(), CancellationToken.None).ConfigureAwait(false);
        if (outcome is not CommandOutcome.Exited { ExitCode: NoDropIn or ConfigurationInError })
        {
            _files.CreateDirectory(Path.GetDirectoryName(DropInFile(unit))!);
            Must(_files.WriteFileAtomically(DropInFile(unit), Encoding.UTF8.GetBytes(Must(ToolAnswers.Read(command, outcome))), _layout.UnitScope));
        }
        else if (_files.FileExists(DropInFile(unit)))
        {
            Must(_files.DeleteFile(DropInFile(unit), _layout.UnitScope));
        }
    }

    /// <summary>Puts every saved file back and removes the ones that did not exist. A failure here leaves the marker, so the next start of the
    /// machine tries again.</summary>
    public async Task RestoreAsync(UpdateMarker marker)
    {
        foreach (var file in marker.Files.Where(f => f.Saved.Length > 0))
        {
            var saved = Content(file.Saved) ?? throw new UpdateStoppedException($"{file.Saved} is gone, so {file.Path} could not be put back");
            Must(file.Path == _layout.Installed ? _files.WriteProgramAtomically(file.Path, saved, _layout.ProductScope) : _files.WriteFileAtomically(file.Path, saved, _layout.UnitScope));
        }

        // systemd must know a new unit before it can end it, so the reload comes first and once more when the files are gone.
        await context.MustAsync(UpdateCommands.ReloadUnits, CancellationToken.None).ConfigureAwait(false);
        var added = marker.Files.Where(f => f.Saved.Length == 0 && _files.FileExists(f.Path)).ToList();
        var addedUnits = added.Select(f => Path.GetFileName(f.Path)).Where(ReleaseFiles.IsUnitName).ToList();
        if (addedUnits.Count > 0)
        {
            await context.MustAsync(UpdateCommands.Disable(addedUnits), CancellationToken.None).ConfigureAwait(false);
        }

        foreach (var file in added)
        {
            Must(_files.DeleteFile(file.Path, _layout.UnitScope));
        }

        await context.MustAsync(UpdateCommands.ReloadUnits, CancellationToken.None).ConfigureAwait(false);
<<<<<<< HEAD
        // Every file is back; a follower that does not start now is doctor's to name, and no reason to put the files back again.
        _ = await ToolAnswers.RunAsync(context.Commands, UpdateCommands.RestartFollower, CancellationToken.None).ConfigureAwait(false);
=======
        await context.MustAsync(UpdateCommands.RestartFollower, CancellationToken.None).ConfigureAwait(false);
>>>>>>> origin/main
    }

    /// <summary>The outcome is on disk before the marker goes: a cut between the two repeats a restore and never hides one.</summary>
    public void Finish(UpdateRecord record)
    {
        Write(record);
        if (_files.FileExists(_layout.Marker))
        {
            Must(_files.DeleteFile(_layout.Marker, _layout.StateScope));
        }
    }

    public void Write(UpdateRecord record) =>
        Must(_files.WriteFileAtomically(_layout.Record, JsonSerializer.SerializeToUtf8Bytes(record, WslCareJsonContext.Default.UpdateRecord), _layout.StateScope));

    private IEnumerable<string> InstalledUnits() => _files.ListFiles(_layout.Units).Select(f => Path.GetFileName(f)).Where(ReleaseFiles.IsUnitName);

    private ReplacedFile Copy(string path, string saved)
    {
        if (Content(path) is not { } content)
        {
            return new(path, string.Empty);
        }

        Must(path == _layout.Installed ? _files.WriteProgramAtomically(saved, content, _layout.ProductScope) : _files.WriteFileAtomically(saved, content, _layout.ProductScope));
        return new(path, saved);
    }

    private byte[]? Content(string path) =>
        _files.ReadRegularFile(path, path == _layout.Installed || path == _layout.PreviousProgram ? UpdateCommands.MaxDownloadBytes : MaxUnitBytes) switch
        {
            FileReadResult.Content content => content.Bytes,
            FileReadResult.Unreadable unreadable => throw new UpdateStoppedException($"{path} could not be read: {unreadable.Reason}"),
            _ => null,
        };

    private string UnitFile(string unit) => context.Paths.Rules.Join(_layout.Units, unit);

    private string DropInFile(string unit) => UnitDropIns.Path(context.Paths, unit);

    private string Saved(string name) => context.Paths.Rules.Join(_layout.Previous, name);
}
