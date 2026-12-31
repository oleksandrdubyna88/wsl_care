using System.Reflection;
using System.Text.Json;

using FluentAssertions;
using WslCare.Core.Actions.Engine;

namespace WslCare.Cli.Tests;

/// <summary>
/// Plan §15s D7 (E10.S0): <c>act … --entry -</c> reads A20's entry ids from STDIN, one per line, under the checks the flag has —
/// 16 lowercase hex, none twice, at most <c>archive.maxRestoreEntries</c>' ceiling, A20 among the actions — because a Windows command
/// line holds 32 767 characters and a month of sessions does not fit as <c>--entry &lt;id&gt;</c> words. The extension sends exactly
/// the request in <c>contracts/requests/act-a20-entry-stdin.json</c> (the plan round's finding 0): these tests parse exactly those
/// bytes, so the two halves cannot drift apart.
/// </summary>
public sealed class ActEntryStdinTests : IDisposable
{
    private readonly DetachedRunHarness _harness = new("entry-stdin");

    public void Dispose() => _harness.Dispose();

    /// <summary>The shared request fixture, read where it lives (stamped by the build, never copied).</summary>
    private static (IReadOnlyList<string> Entries, string Stdin, string[] Preview, string[] Confirm) Fixture()
    {
        var directory = typeof(ActEntryStdinTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "WslCare.ContractsDirectory").Value!;
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "requests", "act-a20-entry-stdin.json")));
        string[] Words(string name) => [.. json.RootElement.GetProperty(name).EnumerateArray().Select(e => e.GetString()!)];
        return (Words("entries"), json.RootElement.GetProperty("stdin").GetString()!, Words("preview"), Words("confirm"));
    }

    // ---------- the shared request (both halves) ----------

    [Fact]
    [Critical]
    public void The_shared_confirm_request_reaches_the_detached_run_with_exactly_its_entries()
    {
        var (entries, stdin, _, confirm) = Fixture();

        var (exit, _, stderr) = CliRun.Over(_harness.Host(stdin: stdin), confirm);

        exit.Should().Be((int)ExitCode.Ok, stderr);
        _harness.Requests().Should().ContainSingle().Which.Should().BeOfType<RunRequestRead.Parsed>().Which.File.ShownEntries.Should().Equal(entries);
    }
}
