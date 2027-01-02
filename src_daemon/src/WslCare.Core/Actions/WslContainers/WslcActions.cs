using System.Globalization;

using WslCare.Core.Config;
using WslCare.Core.Hosting;
using WslCare.Core.Processes.Policy;
using WslCare.Core.Records;
using WslCare.Core.WslContainers;

namespace WslCare.Core.Actions.WslContainers;

/// <summary>What A25, A26 and A27 have in common: they act in the session of the Windows account, from inside WSL, and never wait for an idle
/// machine of their own (the full run has waited already, and one start of the virtual machine must not be spent on a run that is put off).</summary>
public abstract class WslcAction(string id, string summary, IReadOnlyList<CommandTemplate> commands) : ICleanupAction
{
    public ActionId Id { get; } = ActionId.Find(id)!;

    public string Summary => summary;

    public CommandScope Scope => CommandScope.Machine;

    public IdleRule Idle => IdleRule.Never;

    public IReadOnlyList<HostSide> Sides { get; } = [HostSide.Wsl];

    public IReadOnlyList<CommandTemplate> Commands { get; } = [.. WslcCommands.Look, WslcCleanupCommands.OpenDefault, .. commands];

    public TriggerDecision Trigger(ActionPreview preview, EffectiveConfig config) =>
        new(preview.Count > 0, string.Create(CultureInfo.InvariantCulture, $"{preview.Count} to remove"));

    public async Task<ActionPreview> PreviewAsync(ActionContext context, ActionCommands commands, CancellationToken cancellationToken)
    {
        var what = What(context.Config);
        return Stopped(context, what) ?? await WslcEntry.OpenAsync(context, commands, what, Id.Text, cancellationToken).ConfigureAwait(false) switch
        {
            WslcEntry.Open open => await SelectAsync(context, what, open, commands, cancellationToken).ConfigureAwait(false),
            WslcEntry.Closed closed => closed.Preview,
            _ => throw new System.Diagnostics.UnreachableException("WslcEntry is a closed set"),
        };
    }

    /// <summary>The action in words, with the limits in force.</summary>
    protected abstract string What(EffectiveConfig config);

    /// <summary>How many of the shown list are not what they were any more, or may not go.</summary>
    public const string ShownNotCandidatesFact = "shownNotCandidates";

    /// <summary>The refusal of a run by a person that names nothing of what was shown; <c>null</c> for every other run.</summary>
    protected static ActionPreview? WithoutShownList(ActionContext context, string what, string refusal) =>
        context.RunId.Length > 0 && context.Trigger != RunTrigger.Timer && context.ShownVolumes.Names.Count == 0
            ? ActionPreview.Of(what, 0, null, string.Empty, new Dictionary<string, long>(StringComparer.Ordinal), refusal, [])
            : null;

    /// <summary>The preview of an action that has nothing to ask; <c>null</c> when it goes on.</summary>
    protected virtual ActionPreview? Stopped(ActionContext context, string what) => null;

    /// <summary>What may go, by one whole look.</summary>
    private protected abstract Task<ActionPreview> SelectAsync(ActionContext context, string what, WslcEntry.Open open, ActionCommands commands, CancellationToken cancellationToken);

    public Task<ActionRun> RunAsync(ActionContext context, ActionPreview preview, ActionCommands commands, CancellationToken cancellationToken) =>
        preview.Targets.Count > 0 && preview.Carry.TryGetValue(SessionCarry, out var session)
            ? RemoveAsync(context, preview, new WslcRemoval(context, commands, session), commands, session, cancellationToken)
            : Task.FromResult(new ActionRun(0, 0, "nothing to remove", null, null, [], [], string.Empty));

    /// <summary>Removes the targets of <paramref name="preview"/>, each judged again right before.</summary>
    private protected abstract Task<ActionRun> RemoveAsync(ActionContext context, ActionPreview preview, WslcRemoval removal, ActionCommands commands, string session, CancellationToken cancellationToken);

    /// <summary>The session of the preview, for its own run.</summary>
    private const string SessionCarry = "session";

    /// <summary>The time of the look, and when a container had last been made or removed then, for a check right before a removal.</summary>
    private protected const string LookedAtCarry = "lookedAt";

    private protected const string ChangedCarry = "containersChanged";

    private protected static IReadOnlyDictionary<string, string> Carry(WslcLook look) => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [SessionCarry] = look.Session,
        [LookedAtCarry] = Ticks(look.At),
        [ChangedCarry] = Ticks(look.State.ContainersChanged ?? DateTimeOffset.UnixEpoch),
    };

    private protected static string Ticks(DateTimeOffset at) => at.UtcTicks.ToString(CultureInfo.InvariantCulture);

    private protected static IReadOnlyDictionary<string, long> Facts(WslcLook look) =>
        new Dictionary<string, long>(StringComparer.Ordinal) { [WslcRemoval.UsedFact] = look.Space.Used, ["freeBytes"] = look.Space.Free, ["totalBytes"] = look.Space.Total };

    /// <summary>The preview of objects that one look selected, with the look written down.</summary>
    private protected ActionPreview Selected(ActionContext context, string what, WslcLook look, IReadOnlyList<ActionItem> targets, long? bytes, string basis)
    {
        var timer = context.Trigger == RunTrigger.Timer;
        if (WslcEntry.Record(context, look, s => timer ? s.WithFirstLooks(targets.Count > 0 ? [Id.Text] : [], [Id.Text], Id.Text, look.At) : s) is { Length: > 0 } problem)
        {
            return ActionPreview.Unavailable(what, problem);
        }

        return ActionPreview.Of(what, targets.Count, bytes, basis, Facts(look), string.Empty, targets) with
        {
            Skip = targets.Count == 0 ? Joined("nothing to remove", basis) : string.Empty,
            OwnDryWeek = timer && StillDry(context, look.State.FirstLook(Id.Text, look.At), look.At) is { } end ? DryWeek(end) : string.Empty,
            Carry = Carry(look),
        };
    }

    /// <summary>When the timer may remove after a first look at <paramref name="first"/>; <c>null</c> when it may now.</summary>
    protected static DateTimeOffset? StillDry(ActionContext context, DateTimeOffset first, DateTimeOffset now) =>
        first + TimeSpan.FromDays(context.Config.Int(ConfigKeys.Timer.FirstDryWindowDays)) - WslcEntry.RunsEarly is var end && end > now ? end : null;

    protected static string DryWeek(DateTimeOffset end) =>
        string.Create(CultureInfo.InvariantCulture, $"the first week of this cleanup only records what would go; the timer removes from {end.UtcDateTime:yyyy-MM-dd} on");

    /// <summary>The reasons with their numbers: <c>3 used by a container, 1 built here</c>.</summary>
    protected static string Counted(IEnumerable<string> reasons) =>
        string.Join(", ", reasons.Where(r => r.Length > 0).GroupBy(r => r, StringComparer.Ordinal).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Count()} {g.Key}")));

    protected static string Joined(params string[] parts) => string.Join("; ", parts.Where(p => p.Length > 0));

    protected static string Day(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
