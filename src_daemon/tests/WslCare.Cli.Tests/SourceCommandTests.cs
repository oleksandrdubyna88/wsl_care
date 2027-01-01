using FluentAssertions;

using WslCare.Core.Files;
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

    private int Renew(bool root) =>
        CliRun.Over(new CliHost(_sandbox.Paths, _sandbox.Files, TimeProvider.System, new RecordingCommandRunner()) { Privilege = new ProcessPrivilege(root, "a test says so") }, "source", "renew").Exit;

    [Fact]
    [Critical]
    public void A_copied_server_gets_a_new_id_from_root_and_never_while_a_run_is_recorded()
    {
        SourceIdentity.Ensure(_sandbox.Paths, _sandbox.Files);
        var copied = Id;

        Renew(root: false).Should().Be((int)ExitCode.NeedsRoot);
        using (((ExclusiveLock.Held)RunLock.TryTake(_sandbox.Paths, _sandbox.Files)).Handle)
        {
            Renew(root: true).Should().Be((int)ExitCode.Busy);
        }

        Id.Should().Be(copied);
        Renew(root: true).Should().Be((int)ExitCode.Ok);
        Id.Should().NotBeNull().And.NotBe(copied);
    }
}
