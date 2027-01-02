using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;

namespace WslCare.Core.BuildOutput;

/// <summary>
/// One cleaning run (A24, #241), as the account itself: it judges everything afresh, then takes the largest first. Right before a project's
/// folders go, the project is judged once more, git and the copies included, and must be exactly what was judged; then the processes are looked at again if
/// that took long. <c>bin</c> goes before
/// <c>obj</c>, and in <c>obj</c> the record of a build goes last: what a cut leaves still has its proof, so the next run goes on. Without the record only empty folders are left.
/// </summary>
public sealed class BuildOutputClean(BuildOutputScan scan, IBuildFolderFiles folders, TimeProvider clock, CancellationToken cancellationToken)
{
    /// <summary>How long one look at the processes and the start-up files is good for.</summary>
    private static readonly TimeSpan LookIsFresh = TimeSpan.FromSeconds(5);

    private enum Outcome
    {
        Removed,
        Changed,
        Failed,

        /// <summary>The time was used up inside the project.</summary>
        Cut,
    }

    public BuildOutputCleanReport Run(string runId, TimeSpan budget)
    {
        var started = clock.GetTimestamp();
        var found = scan.Run(cancellationToken);
        var left = budget - clock.GetElapsedTime(started);
        using var time = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(time.Token, cancellationToken);
        var (look, done) = (default(Look), new List<(Outcome Outcome, long Bytes, int Files)>());
        foreach (var unit in found.Old.TakeWhile(_ => !stop.IsCancellationRequested))
        {
            try
            {
                look = Fresh(look, stop.Token);
                var now = scan.Again(unit, look.Around, stop.Token);
                look = Fresh(look, stop.Token);
                done.Add(now is not null && scan.ReasonAround(now, look.Around).Length == 0 ? Remove(now, stop.Token) : (Outcome.Changed, 0, 0));
            }
            catch (OperationCanceledException) when (time.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                done.Add((Outcome.Cut, 0, 0));
            }
        }

        int Count(Outcome outcome) => done.Count(d => d.Outcome == outcome);
        return new BuildOutputCleanReport(
            SchemaVersion.Current, runId, found.StoppedBy, Count(Outcome.Removed), done.Sum(d => d.Bytes), done.Sum(d => d.Files), found.Old.Count - done.Count + Count(Outcome.Cut), Count(Outcome.Changed), Count(Outcome.Failed), BuildOutputScanReport.KeptOf(found));
    }

    /// <summary><paramref name="last"/> while it is fresh, counted from its beginning; otherwise a new look.</summary>
    private Look Fresh(Look last, CancellationToken stop)
    {
        var now = clock.GetTimestamp();
        return last.Around is not null && clock.GetElapsedTime(last.Began, now) <= LookIsFresh ? last : new Look(scan.LookAround(stop), now);
    }

    private readonly record struct Look(Surroundings Around, long Began);

    /// <summary>A folder that leads to a record of a build, or the record itself, goes after everything else beside it: what is left after a cut still has its proof.</summary>
    private static BuildInventory RecordsLast(BuildUnit unit, BuildInventory inventory)
    {
        var marks = unit.SdkMarks.Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
        var above = marks.SelectMany(FoldersAbove).ToHashSet(StringComparer.Ordinal);
        return inventory with { Entries = [.. inventory.Entries.OrderBy(e => marks.Contains(e.Path) ? 2 : above.Contains(e.Path) ? 1 : 0)] };
    }

    private static IEnumerable<string> FoldersAbove(string path)
    {
        for (var cut = path.LastIndexOf('/'); cut > 0; cut = path.LastIndexOf('/', cut - 1))
        {
            yield return path[..cut];
        }
    }

    private (Outcome Outcome, long Bytes, int Files) Remove(BuildUnit unit, CancellationToken stop)
    {
        var (bytes, count) = (0L, 0);
        foreach (var (name, inventory) in unit.Folders)
        {
            var removal = folders.RemoveInventory(unit.Project + "/" + name, name == "obj" ? RecordsLast(unit, inventory) : inventory, new DeletionScope(unit.Project, "A24", DeletionPermit.OldBuildOutput), stop);
            (bytes, count) = (bytes + removal.Bytes, count + removal.Files);
            if (removal.Stopped.Length > 0)
            {
                return (removal.Stopped == BuildFolderRemoval.TimeIsUp ? Outcome.Cut : Outcome.Failed, bytes, count);
            }
        }

        return (Outcome.Removed, bytes, count);
    }
}
