using WslCare.Core.Files;
using WslCare.Core.Hosting;
using WslCare.Core.Records;

namespace WslCare.Cli.Commands;

/// <summary>
/// <c>source renew</c> (#285): a copied server has the id of the original, and a collector of many machines would mix their runs. This gives
/// one of the two an id of its own. The records stay; they are collected again under the new id.
/// </summary>
/// <remarks>Exit codes: 0 renewed; 1 it could not be written; 75 a run is being recorded, try again; 77 not root; 81 on Windows, elevated.</remarks>
internal static class SourceCommand
{
    public static int Renew(CliHost host, TextWriter stdout, TextWriter stderr)
    {
        if (host.Paths is WindowsHostPaths && host.Privilege.IsRoot)
        {
            Output.Note(stderr, "the records on Windows are the user's: run it not elevated; nothing was done");
            return (int)ExitCode.NotAsRoot;
        }

        if (host.Paths is LinuxHostPaths && !host.Privilege.IsRoot)
        {
            Output.Note(stderr, $"needs root: the id stands beside the records; {host.Privilege.Basis}; nothing was done");
            return (int)ExitCode.NeedsRoot;
        }

        // A run that records reads the id under this lock.
        if (RunLock.TryTake(host.Paths, host.Files) is not ExclusiveLock.Held held)
        {
            Output.Note(stderr, "another run holds the run lock; nothing was done, try again when it has ended");
            return (int)ExitCode.Busy;
        }

        using (held.Handle)
        {
            var before = SourceIdentity.Read(host.Paths, host.Files).Id ?? "none";
            var (id, problem) = SourceIdentity.Renew(host.Paths, host.Files);
            if (problem is not null)
            {
                Output.Note(stderr, $"the id stays as it was: {problem}");
                return (int)ExitCode.RunFailed;
            }

            return Output.Answer(stdout, $"this machine has the new id {id} (before: {before}); the next collection takes its runs as those of a machine of its own");
        }
    }
}
