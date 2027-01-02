using System.Globalization;
using System.Text.Json.Nodes;

using Serilog.Core;

using WslCare.Cli;
using WslCare.Core.Actions.Engine;
using WslCare.Core.Collectors;
using WslCare.Core.Hosting;
using WslCare.TestSupport;

namespace WslCare.Scenarios;

/// <summary>
/// <c>contracts/golden/windows-status.json</c> (#239): what <c>wsl-care.exe status --json</c> answers on Windows, made by the real verb over a
/// Windows layout with scripted figures, so it is the same on every operating system. The watch wrote its volume sample two minutes before:
/// D: is critical and E: is an empty card reader. The extension's fake Windows program replays it. Checked and written by
/// <see cref="ContractFilesTests"/>.
/// </summary>
internal static class WindowsStatusGolden
{
    public const string File = "golden/windows-status.json";

    private static readonly DateTimeOffset Now = DateTimeOffset.Parse(GoldenContracts.FixedInstant, CultureInfo.InvariantCulture);

    private sealed class Counters : IWindowsCounters
    {
        private const long Gib = ScriptedVolumes.Gib;

        public Reading<HostMemory> Memory() => Reading.Of(new HostMemory(64 * Gib, 24 * Gib));

        public Reading<long> VmmemWorkingSet() => Reading.Of(12 * Gib);

        public Reading<HostCommit> Commit() => Reading.Of(new HostCommit(50 * Gib, 80 * Gib));

        public Reading<long> CompressionWorkingSet() => Reading.Of(Gib);
    }

    public static string Text()
    {
        using var windows = new WindowsSandbox("golden-windows-status");
        var drives = ScriptedVolumes.Of(ScriptedVolumes.Volume("C", 953, 400), ScriptedVolumes.Volume("D", 195, 5), WindowsVolumes.Of("E", NotReady, NotReady));
        Answer(windows, drives, Now.AddMinutes(-2), "watch", "--json");
        var status = Answer(windows, drives, Now, "status", "--json");
        status["productVersion"] = GoldenContracts.FixedVersion;
        status["sampleMilliseconds"] = 0;
        return ContractFilesTests.Indented(status);
    }

    private static Reading<long> NotReady => Reading.Missing<long>("E: is not ready (no disk in the drive, or the volume is not mounted)");

    private static JsonNode Answer(WindowsSandbox windows, IWindowsVolumes drives, DateTimeOffset now, params string[] argv)
    {
        var clock = new FixedTimeProvider(now);
        // Built over a Linux layout first: a host derives its probe from the layout, and the Windows one exists on Windows only.
        var host = new CliHost(ProcfsFixture.PathsAt("/nowhere"), windows.Files, clock, new RecordingCommandRunner()) with
        {
            Paths = windows.Paths,
            Probe = new WindowsProbe(windows.Files, windows.Paths, new Counters(), clock),
            Processes = new FakeProcessTable(),
            Privilege = new ProcessPrivilege(false, "a golden"),
            WindowsVolumes = drives,
        };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = Program.Run(argv, stdout, stderr, host, host.LoadConfig(), Logger.None, CancellationToken.None);
        return exit == 0 ? JsonNode.Parse(stdout.ToString())! : throw new InvalidOperationException($"{argv[0]} ended with {exit}: {stderr}");
    }
}
