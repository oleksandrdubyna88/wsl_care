using WslCare.Core.Actions;
using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.Status;

/// <summary>The cleanups that the timer never runs on this machine because no single login account is the target user (#255).</summary>
/// <param name="Actions">Their ids; a button still runs those of the machine.</param>
public sealed record TimerSkips(IReadOnlyList<string> Actions, string Reason)
{
    /// <summary>Null when the root timer has its target user, so nothing is left out for this reason.</summary>
    public static TimerSkips? From(IHostPaths paths, IFileSystem files, ActionRegistry registry)
    {
        if (paths is not LinuxHostPaths linux || TargetUserDiscovery.Discover(files, linux) is not TargetUserResult.Ambiguous ambiguous)
        {
            return null;
        }

        var kind = HostKinds.Of(paths, files);
        var skipped = ActionId.ExecutionOrder
            .Where(id => id.Timer is TimerSwitch.Auto && registry.Find(id) is { } action && action.Sides.Contains(paths.Side) && !RunsWithoutTargetUser(action, kind))
            .Select(id => id.Text);
        return new([.. skipped], ambiguous.Reason);
    }

    /// <summary>On a machine of its own several people log in and nobody's own settings speak for the machine: its machine layer decides
    /// about the cleanups of the machine. In WSL the accounts belong to one person, who may have switched the cleanup off in a layer that
    /// root cannot choose.</summary>
    public static bool RunsWithoutTargetUser(ICleanupAction action, HostKind kind) => kind == HostKind.Linux && action.Scope == Processes.Policy.CommandScope.Machine;
}
