using FluentAssertions;

using WslCare.Core.Archive;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Archive;

/// <summary>
/// Plan §15r risk consult 9/9.4 #2 — the runuser PAM gate the archive's children start behind (<see cref="RunuserPam"/>): a stack that
/// names <c>pam_systemd</c> would give a child a login session root does not bound. The S4 code round's finding 3 (every include
/// followed, each once) and the S4 own review round S-M2: the gate fails CLOSED — it reads the stack PAM itself would read, and a stack
/// it cannot find, a file it cannot read as root's own or an include by a path refuses. A13 refusing on it is
/// <c>ArchiveActionTests.A13_refuses_where_runusers_pam_stack_would_make_a_login_session</c>.
/// </summary>
public sealed class RunuserPamTests : IDisposable
{
    private readonly LinuxSandbox _sandbox = new("runuser-pam");

    public void Dispose() => _sandbox.Dispose();

    private string Problem(IFileSystem? files = null) => RunuserPam.Problem(_sandbox.Paths, files ?? _sandbox.Files);

    /// <summary>S-M2: Linux-PAM reads a service's stack from /etc/pam.d, else the vendor folder /usr/lib/pam.d (openSUSE ships it
    /// there), else the stack of the service <c>other</c> (Ubuntu's: <c>@include common-session</c>, which names pam_systemd). Each
    /// of these is judged — a stack root cannot find, or an include it would not follow, REFUSES.</summary>
    public static TheoryData<string, string[], string> ClosedStacks => new()
    {
        { "the vendor copy names it", ["/usr/lib/pam.d/runuser=session optional pam_systemd.so"], "/usr/lib/pam.d/runuser names pam_systemd" },
        { "no runuser stack: other's is PAM's", ["/etc/pam.d/other=@include common-session", "/etc/pam.d/common-session=session optional pam_systemd.so"], "/etc/pam.d/common-session names pam_systemd" },
        { "no stack at all", [], "no PAM stack" },
        { "an include found only in the vendor folder", ["/etc/pam.d/runuser=@include common-session", "/usr/lib/pam.d/common-session=session optional pam_systemd.so"], "/usr/lib/pam.d/common-session names pam_systemd" },
        { "an include by a path", ["/etc/pam.d/runuser=@include /etc/pam.d/common-session"], "by a path" },
        { "an include of a dot name", ["/etc/pam.d/runuser=session include ../common-session"], "by a path" },
        { "a bracketed control", ["/etc/pam.d/runuser=session [success=ok default=bad] include common-x", "/etc/pam.d/common-x=session optional pam_systemd.so"], "/etc/pam.d/common-x names pam_systemd" },
    };

    [Theory]
    [Additional]
    [MemberData(nameof(ClosedStacks))]
    public void The_gate_judges_every_stack_PAM_would_read_and_fails_closed(string why, string[] files, string reason)
    {
        foreach (var file in files)
        {
            var at = file.IndexOf('=', StringComparison.Ordinal);
            _sandbox.Write(file[..at], file[(at + 1)..] + "\n");
        }

        Problem().Should().Contain(reason, why);
    }
}
