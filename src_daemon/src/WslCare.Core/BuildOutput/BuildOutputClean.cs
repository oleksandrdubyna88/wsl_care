using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;

namespace WslCare.Core.BuildOutput;

/// <summary>
/// One cleaning run (A24, #241), as the account itself: it judges everything afresh, then takes the largest first. Right before a project's
/// folders go, the project is judged once more, git and the copies included, and must be exactly what was judged. <c>bin</c> goes before
/// <c>obj</c>, and in <c>obj</c> the record of a build goes last: a run that is cut can go on the next time.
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
        var found = scan.Run();
        var left = budget - clock.GetElapsedTime(started);
        using var time = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(time.Token, cancellationToken);
        var (around, seen, done) = (scan.LookAround(), clock.GetTimestamp(), new List<(Outcome Outcome, long Bytes, int Files)>());
        foreach (var unit in found.Old.TakeWhile(_ => !stop.IsCancellationRequested))
        {
            if (clock.GetElapsedTime(seen) > LookIsFresh)
            {
                (around, seen) = (scan.LookAround(), clock.GetTimestamp());
            }

            done.Add(scan.Again(unit, around) is { } now ? Remove(now, stop.Token) : (Outcome.Changed, 0, 0));
        }

        int Count(Outcome outcome) => done.Count(d => d.Outcome == outcome);
        return new BuildOutputCleanReport(
            SchemaVersion.Current, runId, found.StoppedBy, Count(Outcome.Removed), done.Sum(d => d.Bytes), done.Sum(d => d.Files), found.Old.Count - done.Count + Count(Outcome.Cut), Count(Outcome.Changed), Count(Outcome.Failed), BuildOutputScanReport.KeptOf(found));
    }

    private (Outcome Outcome, long Bytes, int Files) Remove(BuildUnit unit, CancellationToken stop)
    {
        var (bytes, count) = (0L, 0);
        foreach (var (name, inventory) in unit.Folders)
        {
            var recordsLast = inventory with { Entries = [.. inventory.Entries.OrderBy(e => BuildProof.IsSdkMark(e.Path))] };
            var removal = folders.RemoveInventory(unit.Project + "/" + name, recordsLast, new DeletionScope(unit.Project, "A24", DeletionPermit.OldBuildOutput), stop);
            (bytes, count) = (bytes + removal.Bytes, count + removal.Files);
            if (removal.Stopped.Length > 0)
            {
                return (removal.Stopped == BuildFolderRemoval.TimeIsUp ? Outcome.Cut : Outcome.Failed, bytes, count);
            }
        }

        return (Outcome.Removed, bytes, count);
    }
}
