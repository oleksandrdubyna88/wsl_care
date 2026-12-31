using FluentAssertions;

using WslCare.Core.Collectors;
using WslCare.Core.Health;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Health;

/// <summary>
/// E15.S2 design §1 (measured 2026-10-11): a systemd unit has no <c>WSL_DISTRO_NAME</c>; a process started through <c>wsl.exe</c> has.
/// So a root run that carries it records it in <c>{state}/distro-name.json</c> — atomically, only when it changed — and the full run
/// takes the environment first, then the file; with neither, the name is not known and the reason says how it becomes known.
/// </summary>
public sealed class DistroIdentityTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
    private readonly SandboxHost _sandbox = new("distro-identity");

    public void Dispose() => _sandbox.Dispose();

    private string Record(string environment, DateTimeOffset at) => DistroIdentity.Record(_sandbox.Paths, _sandbox.Files, environment, at);

    [Theory]
    [Critical]
    [InlineData("../etc")]
    [InlineData("Ubuntu; rm")]
    [InlineData("-Ubuntu")]
    [InlineData("Ubuntu\n")]
    public void A_name_outside_wsls_own_rule_is_neither_recorded_nor_believed(string name)
    {
        Record(name, Now).Should().Contain("is not a distribution name");
        File.Exists(DistroIdentity.File(_sandbox.Paths)).Should().BeFalse();
        DistroIdentity.Resolve(name, Reading.Missing<string>(DistroIdentity.NotKnownYet)).IsAvailable.Should().BeFalse();
    }
}
