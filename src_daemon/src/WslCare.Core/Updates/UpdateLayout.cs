using WslCare.Core.Config;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Processes;

namespace WslCare.Core.Updates;

/// <summary>Where an update works (#257). The programs it starts lie under <c>/opt/wsl-care</c>, which is root's, and not in the
/// temporary folder, which may refuse to start programs.</summary>
public sealed class UpdateLayout(LinuxHostPaths paths)
{
    public const string Action = "daemon-update";

    /// <summary>The installed program, its units and everything an update writes beside them.</summary>
    public string Product { get; } = paths.DistroPath("/opt/wsl-care");

    public string Installed => paths.Rules.Join(Product, "bin", SelfBinary.Name);

    /// <summary>Downloads and the new program before it is installed; emptied before and after every update.</summary>
    public string Work => paths.Rules.Join(Product, "update");

    public string Staged => paths.Rules.Join(Work, SelfBinary.Name);

    public string Gh => paths.Rules.Join(Work, "gh");

    public string GhHome => paths.Rules.Join(Work, "gh-home");

    /// <summary>The files of the version before the last update; the program among them puts them back after a cut (<c>update recover</c>).</summary>
    public string Previous => paths.Rules.Join(Product, "previous");

    public string PreviousProgram => paths.Rules.Join(Previous, SelfBinary.Name);

    public string Units => paths.SystemdUnitDirectory;

    /// <summary>There from the moment the first file is replaced until the outcome is written.</summary>
    public string Marker => paths.Rules.Join(paths.StateDirectory, "update-pending.json");

    /// <summary>Held by the one update that runs.</summary>
    public string Lock { get; } = paths.DistroPath("/run/wsl-care-update.lock");

    /// <summary>How the last update ended.</summary>
    public string Record => paths.Rules.Join(paths.StateDirectory, "update.json");

    public DeletionScope ProductScope => new(Product, Action);

    public DeletionScope UnitScope => new(Units, Action);

    public DeletionScope StateScope => new(paths.StateDirectory, Action);

    /// <summary>The file of one of the update's own programs (<see cref="UpdateCommands"/>), or null for any other name.</summary>
    public static ResolvedExecutable? Resolve(string name) =>
        HostPaths.ForThisMachine() is LinuxHostPaths linux && new UpdateLayout(linux).FileOf(name) is { Length: > 0 } file
            ? ExecutableResolver.IsStartable(file, windows: false) ? new ResolvedExecutable.Found(file) : new ResolvedExecutable.NotFound($"{file} is not there or may not be started")
            : null;

    private string FileOf(string name) => name switch
    {
        UpdateCommands.GhName => Gh,
        UpdateCommands.StagedName => Staged,
        UpdateCommands.InstalledName => Installed,
        _ => string.Empty,
    };
}
