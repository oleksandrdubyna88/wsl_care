using System.Text;

using FluentAssertions;

using WslCare.Core.Actions.Engine;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Records;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Actions;

/// <summary>
/// WR-D1 (PLAN_windows_runner.md §3.2, §3.5): <see cref="DryRunWindow.Peek"/> says what a timer run NOW would decide — "dryRun on",
/// "the first week until …", "not started: the first run starts it" — and never writes the stamp, which only
/// <see cref="DryRunWindow.Decide"/> does, at the first timer run that reaches a gated body.
/// </summary>
public sealed class DryRunPeekTests : IDisposable
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.DefaultNow;

    private readonly SandboxHost _sandbox = new("dry-run-peek");

    public void Dispose() => _sandbox.Dispose();

    private static EffectiveConfig Config(bool dryRun) => ConfigLoader.Load(
    [
        (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults())),
        (new ConfigLayerFile(ConfigLayer.User, "user.json"), new FileReadResult.Content(Encoding.UTF8.GetBytes($$"""{ "dryRun": {{(dryRun ? "true" : "false")}} }"""))),
    ]).Config;

    private string Stamp => DryRunWindow.File(_sandbox.Paths);

    private void WriteStamp(string text)
    {
        Directory.CreateDirectory(_sandbox.Paths.StateDirectory);
        File.WriteAllText(Stamp, text);
    }

    /// <summary>The peek and the decision cannot drift: for every state, what the peek says a timer run would decide is what that
    /// run then decides.</summary>
    [Theory]
    [Additional]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("{ not json", false)]
    [InlineData("-3", false)]
    [InlineData("-8", false)]
    [InlineData("-8", true)]
    public void A_peek_says_what_the_timer_s_decision_then_decides(string stamp, bool dryRun)
    {
        if (stamp.Length > 0)
        {
            WriteStamp(stamp.StartsWith('-') ? $$"""{ "schemaVersion": 1, "at": "{{Now.AddDays(int.Parse(stamp, System.Globalization.CultureInfo.InvariantCulture)):O}}" }""" : stamp);
        }

        var config = Config(dryRun);
        var peek = DryRunWindow.Peek(_sandbox.Paths, _sandbox.Files, config, Now);
        using (Tuning.Use(config))
        {
            var decision = DryRunWindow.Decide(RunTrigger.Timer, config, _sandbox.Paths, _sandbox.Files, Now);

            peek.DryRun.Should().Be(decision.DryRun, decision.Reason);
        }
    }
}
