using FluentAssertions;

using WslCare.Cli.Commands;
using WslCare.Core.Archive;

namespace WslCare.Cli.Tests;

/// <summary>The coai code round over E9.S2b/S3 (findings 2, 9, 11, 17): the archive verbs' one progress writer.</summary>
public sealed class ArchiveProgressTests
{
    private static readonly TimeSpan Long = TimeSpan.FromHours(1);
    private static readonly ArchiveProgressLine File = new("file", 1, 2048, 3);

    [Fact]
    [Additional]
    public void Nothing_is_written_after_the_answer()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var progress = new ArchiveProgress(stdout, stderr, json: true, TimeProvider.System, Long);

        progress.Answer(() => 0);
        progress.Line(File);

        stdout.ToString().Should().BeEmpty();
    }

    [Fact]
    [Additional]
    public void A_heartbeat_comes_when_the_silence_runs_out()
    {
        using var stdout = new StringWriter();
        using var stderr = new SignalWriter();
        using var progress = new ArchiveProgress(stdout, stderr, json: false, TimeProvider.System, TimeSpan.FromMilliseconds(20));

        stderr.Written.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).Should().BeTrue("a heartbeat within the silence");
        progress.Answer(() => 0);

        stderr.First.Should().Contain("archive: still working");
    }

    private sealed class SignalWriter : StringWriter
    {
        public ManualResetEventSlim Written { get; } = new();

        public string First { get; private set; } = string.Empty;

        public override void WriteLine(string? value)
        {
            if (!Written.IsSet)
            {
                First = value ?? string.Empty;
                Written.Set();
            }
        }

        protected override void Dispose(bool disposing)
        {
            Written.Dispose();
            base.Dispose(disposing);
        }
    }
}
