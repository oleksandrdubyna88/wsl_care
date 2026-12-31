using System.Text;

using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// The three layers (plan §6) and what an invalid one does to the run (plan §15a #1): observe-only,
/// the error named with file and line, the user's valid keys still in force, no default sneaking back.
/// </summary>
public sealed class ConfigLoaderTests
{
    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "/etc/wsl-care/config.json");
    private static readonly ConfigLayerFile User = new(ConfigLayer.User, "/home/me/.config/wsl-care/config.json");

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static (ConfigLayerFile, FileReadResult) Layer(ConfigLayerFile file, string json) => (file, new FileReadResult.Content(Encoding.UTF8.GetBytes(json)));

    [Fact]
    [Critical]
    public void The_user_layer_overrides_the_machine_layer_which_overrides_the_defaults_and_each_value_names_its_layer()
    {
        var result = ConfigLoader.Load(
        [
            Defaults(),
            Layer(Machine, """{ "volumes": { "anonymousMaxGb": 30, "anonymousMaxCount": 200 } }"""),
            Layer(User, """{ "volumes": { "anonymousMaxGb": 40 }, "dryRun": false }"""),
        ]);

        result.Should().BeOfType<ConfigLoadResult.Valid>();
        result.Config.Entry(ConfigKeys.Volumes.AnonymousMaxGb).Should().Be(new ConfigEntry(ConfigKeys.Volumes.AnonymousMaxGb, new ConfigValue.Int(40), ConfigLayer.User));
        result.Config.Entry(ConfigKeys.Volumes.AnonymousMaxCount).Should().Be(new ConfigEntry(ConfigKeys.Volumes.AnonymousMaxCount, new ConfigValue.Int(200), ConfigLayer.Machine));
        result.Config.Entry(ConfigKeys.DryRun).Layer.Should().Be(ConfigLayer.User);
        result.Config.Entry(ConfigKeys.Volumes.AnonymousOlderThanDays).Layer.Should().Be(ConfigLayer.Default);
    }

    [Fact]
    [Critical]
    public void An_unknown_key_makes_the_run_observe_only_names_file_and_line_and_keeps_the_valid_keys_of_the_same_file()
    {
        var result = ConfigLoader.Load(
        [
            Defaults(),
            (Machine, new FileReadResult.Missing()),
            Layer(User, "{\n  \"auto\": { \"A4\": false },\n  \"volumes\": { \"anonymousMaxGB\": 40 }\n}"),
        ]);

        var observeOnly = result.Should().BeOfType<ConfigLoadResult.ObserveOnly>().Subject;
        var error = observeOnly.Errors.Should().ContainSingle().Subject;
        error.File.Should().Be(User);
        error.Line.Should().Be(3);
        error.Message.Should().Contain("volumes.anonymousMaxGB").And.Contain("unknown key");
        result.Config.Bool(ConfigKeys.Auto.A4).Should().BeFalse("the valid key of the broken file still applies — a default must never re-enable an action the user switched off");
        result.Config.Int(ConfigKeys.Volumes.AnonymousMaxGb).Should().Be(20);
    }
}
