using WslCare.Core.Collectors;
using WslCare.Core.Files;

namespace WslCare.Core.WslContainers;

/// <summary>
/// One whole look at a session: every container, image and layer, what Docker's events still say, and the free space, with
/// <see cref="State"/> brought up to date by it. A part that cannot be read makes the whole look unavailable: "no container uses it" is
/// only true when every container was read.
/// </summary>
/// <param name="At">The earlier of our clock and the session's.</param>
public sealed record WslcLook(
    DateTimeOffset At,
    string Session,
    IReadOnlyList<WslcContainer> Containers,
    IReadOnlyList<WslcImage> Images,
    IReadOnlyDictionary<string, LayerUse> Layers,
    WslcSpace Space,
    IReadOnlyList<MountEntry> Mounts,
    WslcState State)
{
    /// <summary>How far the clock inside may be from ours: every age compares the two. Not configurable.</summary>
    public static readonly TimeSpan ClockGap = TimeSpan.FromMinutes(5);

    /// <param name="ask">The session's questions.</param>
    /// <param name="session">Its name.</param>
    /// <param name="clock">Our clock.</param>
    /// <param name="before">What the looks before this one left.</param>
    /// <param name="keep">The longest age that the settings ask for (<see cref="WslcMemory.Keep"/>).</param>
    /// <param name="cancellationToken">A signal.</param>
    public static async Task<Reading<WslcLook>> ReadAsync(WslcQuestions ask, string session, TimeProvider clock, WslcStateLoad before, TimeSpan keep, CancellationToken cancellationToken)
    {
        // First: what comes or goes while the rest is read then has a date that the next look does not know.
        var changed = await ask.AskAsync(WslcCommands.ContainersChanged, [], WslcAnswers.ContainersChanged, cancellationToken).ConfigureAwait(false);
        var inside = (await ask.AskAsync(WslcCommands.Clock, [], WslcAnswers.Clock, cancellationToken).ConfigureAwait(false)).Bind(at => Agreed(at, clock.GetUtcNow()));
        if (inside is not Reading<DateTimeOffset>.Available { Value: var now })
        {
            return Reading.Missing<WslcLook>(inside.ReasonOrEmpty);
        }

        var engine = await ask.AskAsync(WslcCommands.Engine, [], WslcAnswers.Engine, cancellationToken).ConfigureAwait(false);
        var mounts = await ask.AskAsync(WslcCommands.Mounts, [], text => Reading.Of(MountTable.Parse(text)), cancellationToken).ConfigureAwait(false);
        var containers = await ContainersAsync(ask, cancellationToken).ConfigureAwait(false);
        var events = await ask.AskAsync(WslcCommands.Events, [], WslcAnswers.Events, cancellationToken).ConfigureAwait(false);
        var images = await ImagesAsync(ask, cancellationToken).ConfigureAwait(false);
        var layers = await ask.AskAsync(WslcCommands.LayerUses, [], WslcAnswers.LayerUses, cancellationToken).ConfigureAwait(false);
        var space = await ask.AskAsync(WslcCommands.FreeSpace, [], WslcAnswers.Space, cancellationToken).ConfigureAwait(false);
        return engine.Bind(id => mounts.Bind(m => containers.Bind(c => changed.Bind(d => events.Bind(e => images.Bind(i => layers.Bind(l => space.Map(s =>
            new WslcLook(now, session, c, i, l, s, m, before.Known(now).For(id, now).Observe(new WslcSight(c, e, i, l, d), now, keep))))))))));
    }

    /// <summary>Every container, running or not.</summary>
    public static async Task<Reading<IReadOnlyList<WslcContainer>>> ContainersAsync(WslcQuestions ask, CancellationToken cancellationToken) =>
        await ask.AskAsync(WslcCommands.Containers, [], text => WslcAnswers.Ids(text, string.Empty), cancellationToken).ConfigureAwait(false) switch
        {
            Reading<IReadOnlyList<string>>.Available { Value: var ids } => await ask.AskEachAsync(WslcCommands.ContainerDetails, ids, WslcAnswers.Containers, cancellationToken).ConfigureAwait(false),
            var failed => Reading.Missing<IReadOnlyList<WslcContainer>>(failed.ReasonOrEmpty),
        };

    private static async Task<Reading<IReadOnlyList<WslcImage>>> ImagesAsync(WslcQuestions ask, CancellationToken cancellationToken) =>
        await ask.AskAsync(WslcCommands.Images, [], text => WslcAnswers.Ids(text, "sha256:"), cancellationToken).ConfigureAwait(false) switch
        {
            Reading<IReadOnlyList<string>>.Available { Value: var ids } => await ask.AskEachAsync(WslcCommands.ImageDetails, ids, WslcAnswers.Images, cancellationToken).ConfigureAwait(false),
            var failed => Reading.Missing<IReadOnlyList<WslcImage>>(failed.ReasonOrEmpty),
        };

    private static Reading<DateTimeOffset> Agreed(DateTimeOffset inside, DateTimeOffset ours) =>
        (inside - ours).Duration() <= ClockGap
            ? Reading.Of(inside < ours ? inside : ours)
            : Reading.Missing<DateTimeOffset>($"the clock of WSL containers ({inside.UtcDateTime:yyyy-MM-dd HH:mm}) differs from ours ({ours.UtcDateTime:yyyy-MM-dd HH:mm}) by more than {ClockGap.TotalMinutes:0} minutes, so no age can be trusted");
}
