using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;

namespace WslCare.Core.BuildOutput;

/// <summary>
/// One cleaning run (A24, #241), as the account itself: it judges everything afresh, then takes the largest first. Right before a project's
/// folders go they are read again and must be exactly what was judged, and no process may have come to use them. <c>bin</c> goes before
/// <c>obj</c>, which holds the record that proves <c>bin</c>: a run that is cut between them can go on the next time.
/// </summary>
public sealed class BuildOutputClean(BuildOutputScan scan, IBuildFolderFiles folders, TimeProvider clock, CancellationToken cancellationToken)
{
    /// <summary>How long one look at the processes is good for.</summary>
    private static readonly TimeSpan UseIsFresh = TimeSpan.FromSeconds(5);

    private enum Outcome
    {
        Removed,
        Changed,
        Failed,
    }

    public BuildOutputCleanReport Run(string runId, TimeSpan budget)
    {
        var started = clock.GetTimestamp();
        var found = scan.Run();
        var (use, seen, done) = (found.Use, clock.GetTimestamp(), new List<(Outcome Outcome, long Bytes, int Files)>());
        foreach (var unit in found.Old.TakeWhile(_ => clock.GetElapsedTime(started) < budget && !cancellationToken.IsCancellationRequested))
        {
            if (clock.GetElapsedTime(seen) > UseIsFresh)
            {
                (use, seen) = (scan.UseNow(), clock.GetTimestamp());
            }

            done.Add(Same(unit, scan.Read(unit.Project)) && scan.UseReason(unit.Project, use).Length == 0 ? Remove(unit) : (Outcome.Changed, 0, 0));
        }

        int Count(Outcome outcome) => done.Count(d => d.Outcome == outcome);
        return new BuildOutputCleanReport(
            SchemaVersion.Current, runId, !found.Cut, Count(Outcome.Removed), done.Sum(d => d.Bytes), done.Sum(d => d.Files), found.Old.Count - done.Count, Count(Outcome.Changed), Count(Outcome.Failed), BuildOutputScanReport.KeptOf(found));
    }

    private static bool Same(BuildUnit judged, BuildUnit now) => Same(judged.Bin, now.Bin) && Same(judged.Obj, now.Obj);

    private static bool Same(BuildInventory? judged, BuildInventory? now) =>
        (judged, now) is (null, null) || (judged is not null && now is not null && judged.Folder == now.Folder && now.Problem.Length == 0 && judged.Entries.ToHashSet().SetEquals(now.Entries));

    private (Outcome Outcome, long Bytes, int Files) Remove(BuildUnit unit)
    {
        var (bytes, count) = (0L, 0);
        foreach (var (name, inventory) in unit.Folders)
        {
            var removal = folders.RemoveInventory(unit.Project + "/" + name, inventory, new DeletionScope(unit.Project, "A24", DeletionPermit.OldBuildOutput), cancellationToken);
            (bytes, count) = (bytes + removal.Bytes, count + removal.Files);
            if (removal.Stopped.Length > 0)
            {
                return (Outcome.Failed, bytes, count);
            }
        }

        return (Outcome.Removed, bytes, count);
    }
}
