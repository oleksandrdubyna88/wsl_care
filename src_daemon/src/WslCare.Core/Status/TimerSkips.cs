using WslCare.Core.Actions;
using WslCare.Core.Files;
using WslCare.Core.Hosting;

namespace WslCare.Core.Status;

/// <summary>The cleanups that the timer never runs on this machine because no single login account is the target user (#255).</summary>
/// <param name="Actions">Their ids; a button still runs those of the machine.</param>
public sealed record TimerSkips(IReadOnlyList<string> Actions, string Reason)
{
    /// <summary>Null when the timer leaves nothing out for this reason. Asks for the ROOT timer's target user, whoever runs <c>status</c>.</summary>
    public static TimerSkips? From(IHostPaths paths, IFileSystem files, ActionRegistry registry)
    {
        if (paths is not LinuxHostPaths linux || TargetUserDiscovery.Discover(files, linux) is not TargetUserResult.Ambiguous ambiguous)
        {
            return null;
        }

        var kind = HostKinds.Of(paths, files);
        var skipped = ActionId.ExecutionOrder
            .Where(id => id.Timer is TimerSwitch.Auto && registry.Find(id) is { } action && action.Sides.Contains(paths.Side) && !action.RunsWithoutTargetUser(kind))
            .Select(id => id.Text).ToList();
        return skipped.Count == 0 ? null : new(skipped, $"{ambiguous.Reason}; name one under [user] default= in {linux.WslConfFile} and the timer acts for that account");
    }
}
