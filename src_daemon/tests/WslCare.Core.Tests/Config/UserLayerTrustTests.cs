using System.Text;

using FluentAssertions;

using WslCare.Core.Actions;
using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// Plan §15q R1.2, R1.3, R1.6: how far a run trusts the user layer it reads. Its own layer: fully. Another account's layer read
/// by ROOT: fully while WSL interop gives that account root anyway — except root's audit-log keys, which only tighten — and,
/// without interop, only in each root-effective key's safe direction. A value not taken is a notice, never an error.
/// </summary>
public sealed class UserLayerTrustTests
{
    private static readonly ConfigLayerFile Machine = new(ConfigLayer.Machine, "/etc/wsl-care/config.json");
    private static readonly ConfigLayerFile User = new(ConfigLayer.User, "/home/me/.config/wsl-care/config.json");

    private static readonly UserLayerTrust RootWithInterop = new(1000, ForRoot: true, LoosenRefused: string.Empty, Skipped: string.Empty);

    private static readonly UserLayerTrust RootWithoutInterop = new(1000, ForRoot: true, LoosenRefused: "WSL interop is not registered", Skipped: string.Empty);

    private static (ConfigLayerFile, FileReadResult) Defaults() => (ConfigLoader.DefaultsFile, new FileReadResult.Content(ConfigLoader.EmbeddedDefaults()));

    private static (ConfigLayerFile, FileReadResult) Layer(ConfigLayerFile file, string json) => (file, new FileReadResult.Content(Encoding.UTF8.GetBytes(json)));

    private const string Loosening = """
        { "dryRun": false, "auto": { "A5": true }, "containers": { "stoppedOlderThanDays": 0 }, "processes": { "families": ["node"] },
          "thresholds": { "memAvailableActPercent": 50 } }
        """;

    [Fact]
    [Critical]
    public void With_interop_disabled_a_user_value_can_only_tighten_root()
    {
        var result = ConfigLoader.Load([Defaults(), (Machine, new FileReadResult.Missing()), Layer(User, Loosening)], RootWithoutInterop);

        result.IsObserveOnly.Should().BeFalse("a value root does not take is a notice, not an error that stops every action");
        result.Config.Bool(ConfigKeys.DryRun).Should().BeTrue();
        result.Config.Bool(ConfigKeys.Auto.A5).Should().BeFalse();
        result.Config.Int(ConfigKeys.Containers.StoppedOlderThanDays).Should().Be(7);
        result.Config.TextList(ConfigKeys.Processes.Families).Should().Equal("dotnet-build-servers", "testhost", "language-servers");
        result.Config.Int(ConfigKeys.Thresholds.MemAvailableActPercent).Should().Be(15);
        result.Notices.Select(n => n.Key).Should().BeEquivalentTo(
            ["", "dryRun", "auto.A5", "containers.stoppedOlderThanDays", "processes.families", "thresholds.memAvailableActPercent"]);
        // coai E7 code round #8: the long explanation ONCE, as the notice without a key; each key its short fact.
        result.Notices.Should().ContainSingle(n => n.Key.Length == 0).Which.Message.Should().Contain("WSL interop is not registered");
        result.Notices.Where(n => n.Key.Length > 0).Should().OnlyContain(n => n.Message.Contains("is ignored") && !n.Message.Contains("WSL interop is not registered") && n.Message.Length < 200);
    }

    [Fact]
    [Additional]
    public void The_safe_direction_is_judged_against_the_machine_layer_not_only_the_default()
    {
        var result = ConfigLoader.Load(
            [Defaults(), Layer(Machine, """{ "containers": { "stoppedOlderThanDays": 30 } }"""), Layer(User, """{ "containers": { "stoppedOlderThanDays": 14 } }""")],
            RootWithoutInterop);

        result.Config.Int(ConfigKeys.Containers.StoppedOlderThanDays).Should().Be(30, "14 is tighter than the default but looser than the machine's 30");
        result.Notices.Where(n => n.Key.Length > 0).Should().ContainSingle().Which.Key.Should().Be("containers.stoppedOlderThanDays");
    }

    [Fact]
    [Additional]
    public void With_interop_the_target_users_layer_steers_root_but_not_roots_own_audit_log()
    {
        var result = ConfigLoader.Load(
            [Defaults(), (Machine, new FileReadResult.Missing()), Layer(User, """{ "dryRun": false, "logging": { "minimumLevel": "Error", "retentionDays": 1 } }""")],
            RootWithInterop);

        result.Config.Bool(ConfigKeys.DryRun).Should().BeFalse("with interop the target user can be root anyway: the layer is their intent");
        result.Config.Text(ConfigKeys.Logging.MinimumLevel).Should().Be("Information");
        result.Config.Int(ConfigKeys.Logging.RetentionDays).Should().Be(14);
        result.Notices.Select(n => n.Key).Should().BeEquivalentTo(["logging.minimumLevel", "logging.retentionDays"]);
    }

    [Fact]
    [Critical]
    public void The_three_redaction_numbers_are_taken_from_the_machine_layer_and_ignored_from_the_user_layer_even_where_root_trusts_it()
    {
        const string json = """{ "processes": { "secretMinChars": 12, "shownSafeArgs": 0, "maxJudgedArgChars": 1024 } }""";

        var fromUser = ConfigLoader.Load([Defaults(), (Machine, new FileReadResult.Missing()), Layer(User, json)], RootWithInterop);
        var fromMachine = ConfigLoader.Load([Defaults(), Layer(Machine, json), (User, new FileReadResult.Missing())]);

        fromUser.Config.Int(ConfigKeys.Processes.SecretMinChars).Should().Be(20, "a user layer must not move what root writes into a shared history");
        fromUser.Notices.Select(n => n.Key).Should().BeEquivalentTo(["processes.secretMinChars", "processes.shownSafeArgs", "processes.maxJudgedArgChars"]);
        fromMachine.Config.Int(ConfigKeys.Processes.SecretMinChars).Should().Be(12);
        fromMachine.Config.Int(ConfigKeys.Processes.ShownSafeArgs).Should().Be(0);
        fromMachine.Config.Int(ConfigKeys.Processes.MaxJudgedArgChars).Should().Be(1024);
        fromMachine.Notices.Should().BeEmpty();
    }

    [Fact]
    [Critical]
    public void Root_reading_the_target_users_layer_requires_that_user_to_own_it()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "file owners are Linux's: run in WSL or on the Linux legs");
        using var root = new TempRoot("user-layer-owner");
        var paths = ProcfsFixture.PathsAt(root.Path);
        var files = new PhysicalFileSystem(paths); // owners checked as named, as on a machine
        var layer = paths.UserConfigFile;
        Directory.CreateDirectory(Path.GetDirectoryName(layer)!);
        File.WriteAllText(layer, """{ "dryRun": false }""");
        var someoneElse = RegularFiles.EffectiveUid() + 4242;

        var result = ConfigLoader.Load(paths, files, new UserLayerTrust(someoneElse, ForRoot: true, string.Empty, string.Empty));

        result.Should().BeOfType<ConfigLoadResult.ObserveOnly>();
        result.Errors.Should().ContainSingle().Which.Message.Should().Contain($"not uid {someoneElse}");
        result.Config.Bool(ConfigKeys.DryRun).Should().BeTrue();
    }

    [Fact]
    [Critical]
    public void The_trust_follows_whose_home_the_paths_follow()
    {
        var target = new HomeOwner.Target(new TargetUser("me", 1000, "/home/me"), "test");

        UserLayerTrusts.For(target, static () => string.Empty).Should().Be(RootWithInterop);
        UserLayerTrusts.For(target, static () => "WSL interop is not registered").LoosenRefused.Should().Contain("WSL interop is not registered").And.Contain("only tighten");
        UserLayerTrusts.For(new HomeOwner.Unknown("two accounts"), static () => string.Empty).Skipped.Should().Contain("two accounts");
        UserLayerTrusts.For(new HomeOwner.ThisProcess("not root"), () => throw new InvalidOperationException("an unprivileged run never asks")).Should().Be(UserLayerTrust.OwnLayer());
    }
}
