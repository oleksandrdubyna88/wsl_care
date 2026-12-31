using FluentAssertions;

using WslCare.Core.Config;
using WslCare.Core.Files;
using WslCare.Core.Files.Deletion;
using WslCare.TestSupport;

namespace WslCare.Core.Tests.Config;

/// <summary>
/// <c>config set</c> / <c>config reset</c> write ONLY the user layer, atomically, and repair a broken
/// one on the way (plan §15a #1).
/// </summary>
public sealed class UserConfigWriterTests
{
    private static UserConfigWriter Writer(SandboxHost host) => new(host.Paths, host.Files, new FixedTimeProvider());

    [Fact]
    [Critical]
    public void Set_keeps_the_other_valid_keys_and_overwrites_the_same_key()
    {
        using var host = new SandboxHost("writer-keep");
        host.WriteUserConfig("""{ "dryRun": false, "volumes": { "anonymousMaxGb": 25 } }""");

        var result = Writer(host).Set(ConfigKeys.Volumes.AnonymousMaxGb, new ConfigValue.Int(30));

        result.Should().BeOfType<UserConfigWriteResult.Written>().Which.KeyWasPresent.Should().BeTrue();
        var config = ConfigLoader.Load(host.Paths, host.Files).Config;
        config.Bool(ConfigKeys.DryRun).Should().BeFalse();
        config.Int(ConfigKeys.Volumes.AnonymousMaxGb).Should().Be(30);
    }

    [Fact]
    [Critical]
    public void Set_on_a_file_with_invalid_keys_drops_them_names_them_and_leaves_a_valid_file()
    {
        using var host = new SandboxHost("writer-repair");
        host.WriteUserConfig("""{ "dryRun": false, "volumes": { "anonymousMaxGB": 1 }, "npm": { "maxCacheGb": -5 } }""");
        ConfigLoader.Load(host.Paths, host.Files).IsObserveOnly.Should().BeTrue("the fixture must be invalid, or this test proves nothing");

        var result = Writer(host).Set(ConfigKeys.Journal.KeepDays, new ConfigValue.Int(10));

        var written = result.Should().BeOfType<UserConfigWriteResult.Written>().Subject;
        written.DroppedKeys.Should().BeEquivalentTo("volumes.anonymousMaxGB", "npm.maxCacheGb");
        written.MovedAsideTo.Should().BeEmpty();
        written.PinnedDryRun.Should().BeTrue("two entries were lost, so the repair turns the timer dry (retro gate over PR #4)");
        var loaded = ConfigLoader.Load(host.Paths, host.Files);
        loaded.Should().BeOfType<ConfigLoadResult.Valid>("set must leave a valid user layer behind");
        loaded.Config.Bool(ConfigKeys.DryRun).Should().BeTrue("a lossy repair pins dryRun, overriding even the kept dryRun = false");
        loaded.Config.Int(ConfigKeys.Journal.KeepDays).Should().Be(10);
    }

    [Fact]
    [Critical]
    public void Set_on_a_file_that_is_not_json_moves_it_aside_with_a_utc_stamp_and_writes_a_fresh_one()
    {
        using var host = new SandboxHost("writer-broken");
        host.WriteUserConfig("{ this is not json");

        var result = Writer(host).Set(ConfigKeys.DryRun, new ConfigValue.Bool(false));

        var written = result.Should().BeOfType<UserConfigWriteResult.Written>().Subject;
        written.MovedAsideTo.Should().Be(host.Paths.UserConfigFile + ".broken-20261002T120000Z");
        File.ReadAllText(written.MovedAsideTo).Should().Be("{ this is not json", "the user's text is never discarded");
        var loaded = ConfigLoader.Load(host.Paths, host.Files);
        loaded.Should().BeOfType<ConfigLoadResult.Valid>();
        loaded.Config.Bool(ConfigKeys.DryRun).Should().BeFalse();
    }

    // Retro gate over PR #4 (plan round, accepted): a repair that LOSES something the person wrote must not hand the timer the
    // defaults it hid — auto.A4 = off lost with an unparseable file is A4 = on (its default) at the next timer run.
    [Fact]
    [Critical]
    public void A_repair_that_discards_an_unparseable_layer_turns_the_timer_dry_rather_than_back_on_by_default()
    {
        using var host = new SandboxHost("writer-repair-pins-dry");
        host.WriteMachineConfig("""{ "dryRun": false }""");
        host.WriteUserConfig("""{ "auto": { "A4": false }, oops }""");
        ConfigLoader.Load(host.Paths, host.Files).IsObserveOnly.Should().BeTrue("the fixture must be broken, or this test proves nothing");

        Writer(host).Set(ConfigKeys.RefreshSeconds, new ConfigValue.Int(120)).Should().BeOfType<UserConfigWriteResult.Written>();

        var config = ConfigLoader.Load(host.Paths, host.Files).Config;
        config.Entry(ConfigKeys.DryRun).Should().Be(
            new ConfigEntry(ConfigKeys.DryRun, new ConfigValue.Bool(true), ConfigLayer.User),
            "the A4 = off the person wrote is lost with the file, and its default (on) must not reach the timer unseen");
        config.Int(ConfigKeys.RefreshSeconds).Should().Be(120);
    }

    // Fix-PR plan round (retro gate over PR #4): the move aside and the write are two steps, so a write that fails after the
    // move left NO user layer — the next timer run loaded the defaults the repair exists to keep away.
    [Fact]
    [Additional]
    public void A_write_that_fails_after_the_move_aside_puts_the_broken_layer_back()
    {
        using var host = new SandboxHost("writer-write-fails");
        host.WriteUserConfig("""{ "auto": { "A4": false }, oops }""");
        var writer = new UserConfigWriter(host.Paths, new FailingWrites(host.Files), new FixedTimeProvider());

        var set = () => writer.Set(ConfigKeys.RefreshSeconds, new ConfigValue.Int(120));

        set.Should().Throw<IOException>();
        File.ReadAllText(host.Paths.UserConfigFile).Should().Be("""{ "auto": { "A4": false }, oops }""", "the person's layer is back where it was");
        Directory.GetFiles(Path.GetDirectoryName(host.Paths.UserConfigFile)!, "config.json.broken-*").Should().BeEmpty();
    }

    private sealed class FailingWrites(IFileSystem inner) : DelegatingFileSystem(inner)
    {
        public override DeletionVerdict WriteFileAtomically(string path, ReadOnlySpan<byte> content, DeletionScope scope) =>
            throw new IOException("No space left on device");
    }
}
