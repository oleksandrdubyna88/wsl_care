using FluentAssertions;

using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.Core.Hosting;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Cli.Tests;

/// <summary>A copied server gets an id of its own (#285).</summary>
public sealed class SourceCommandTests : IDisposable
{
    private readonly SandboxHost _sandbox = new("source-cmd");

    public void Dispose() => _sandbox.Dispose();

    private string? Id => SourceIdentity.Read(_sandbox.Paths, _sandbox.Files).Id;

    /// <summary>On Linux root may, on Windows a process that is not elevated.</summary>
    private static readonly bool May = !OperatingSystem.IsWindows();

    private (int Exit, string Stdout, string Stderr) Renew(bool root, IFileSystem? files = null) =>
        CliRun.Over(new CliHost(_sandbox.Paths, files ?? _sandbox.Files, TimeProvider.System, new RecordingCommandRunner()) { Privilege = new ProcessPrivilege(root, "a test says so") }, "source", "renew");

    [Fact]
    [Critical]
    public void A_copied_server_gets_a_new_id_from_the_one_who_may_and_never_while_a_run_is_recorded()
    {
        string? copied;
        using (((ExclusiveLock.Held)RunLock.TryTake(_sandbox.Paths, _sandbox.Files)).Handle)
        {
            SourceIdentity.Ensure(_sandbox.Paths, _sandbox.Files);
            copied = Id;
            SourceIdentity.Ensure(_sandbox.Paths, _sandbox.Files);
            Id.Should().Be(copied, "a recorded run never changes it");
        }

        Renew(!May).Exit.Should().Be((int)(May ? ExitCode.NeedsRoot : ExitCode.NotAsRoot));
        using (((ExclusiveLock.Held)RunLock.TryTake(_sandbox.Paths, _sandbox.Files)).Handle)
        {
            Renew(May).Exit.Should().Be((int)ExitCode.Busy);
        }

        Renew(May, new FullDisk(_sandbox.Files)).Exit.Should().Be((int)ExitCode.RunFailed);
        Id.Should().Be(copied);
        var renewed = Renew(May);
        renewed.Exit.Should().Be((int)ExitCode.Ok);
        Id.Should().NotBeNull().And.NotBe(copied);
        renewed.Stdout.Should().Contain($"new id {Id} (before: {copied})");
    }

    private sealed class FullDisk(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) => throw new IOException("no space left on device");
    }
}
